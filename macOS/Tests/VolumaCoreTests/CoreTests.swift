import XCTest
import CoreGraphics
@testable import VolumaCore

final class CoreTests: XCTestCase {
    private var root: URL!
    private let fm = FileManager.default

    override func setUpWithError() throws {
        root = fm.temporaryDirectory.physicalURL.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: root, withIntermediateDirectories: false)
    }
    override func tearDownWithError() throws {
        try fm.removeItem(at: root)
    }
    @discardableResult
    private func sample(_ name: String, size: Int = 16384) throws -> URL {
        let url = root.appendingPathComponent(name)
        try fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(repeating: 7, count: size).write(to: url)
        return url
    }
    private func allocated(_ url: URL) throws -> Int64 {
        var s = stat()
        XCTAssertEqual(lstat(url.path, &s), 0)
        return s.st_blocks * 512
    }

    func testDiskPhysicalSizesSearchAndHardLinks() async throws {
        let a = try sample("素材/电影.MP4"), b = try sample("archive/b.zip", size: 8102)
        try fm.linkItem(at: b, to: root.appendingPathComponent("other"))
        try fm.createSymbolicLink(at: root.appendingPathComponent("loop"), withDestinationURL: root)
        let index = DiskIndex(root: root)
        try await index.scan()
        let page = try await index.page()
        XCTAssertEqual(page.stats.bytes, try allocated(a) + allocated(b))
        XCTAssertEqual(page.trail.first?.files, 3)
        XCTAssertEqual(page.rows.count, 3)
        XCTAssertEqual(page.rows.reduce(0) { $0 + $1.bytes }, page.stats.bytes)
        let match = try await index.page(query: "*.mp4")
        XCTAssertEqual(match.rows.first?.path, a.path)
        let pathMatch = try await index.page(query: "素材\\电影")
        XCTAssertEqual(pathMatch.rows.count, 1)
        let group = try XCTUnwrap(page.rows.first { $0.name == "素材" })
        let detail = try await index.page(group.id)
        XCTAssertEqual(detail.trail.count, 2)
        XCTAssertEqual(detail.rows.first?.group, .media)
        let partial = try await index.page(query: "b.?ip")
        XCTAssertEqual(partial.total, 1)
    }
    func testUpdateHandlesNewResizedMovedAndDeletedEntries() async throws {
        let index = DiskIndex(root: root)
        try await index.scan()
        let file = try sample("sub/dir/file.bin")
        await index.update([file.path])
        var page = try await index.page()
        XCTAssertEqual(page.stats.objects, 4)
        XCTAssertEqual(page.stats.bytes, try allocated(file))
        try Data(repeating: 42, count: 74000).write(to: file)
        await index.update([file.path])
        page = try await index.page()
        XCTAssertEqual(page.rows.first?.bytes, try allocated(file))
        let moved = root.appendingPathComponent("renamed")
        let old = root.appendingPathComponent("sub")
        try fm.moveItem(at: old, to: moved)
        await index.update([old.path, moved.path])
        page = try await index.page(query: "*.bin")
        XCTAssertEqual(page.rows.map(\.path), [moved.appendingPathComponent("dir/file.bin").path])
        try fm.removeItem(at: moved)
        await index.update([moved.path], dropped: false)
        page = try await index.page()
        XCTAssertEqual(page.stats.objects, 1)
        XCTAssertEqual(page.stats.bytes, 0)
        XCTAssertTrue(page.rows.isEmpty)
        await index.update([], dropped: true)
        page = try await index.page()
        XCTAssertTrue(page.needsRefresh)
    }
    func testNoFollowOnReplacement() async throws {
        let folder = root.appendingPathComponent("visible")
        let file = try sample("visible/leaf/doc.txt")
        try sample("outside/doc.txt")
        let index = DiskIndex(root: folder)
        try await index.scan()
        let leaf = file.deletingLastPathComponent()
        try fm.removeItem(at: leaf)
        try fm.createSymbolicLink(at: leaf, withDestinationURL: root.appendingPathComponent("outside"))
        await index.update([file.path])
        let page = try await index.page()
        XCTAssertTrue(page.rows.isEmpty)
    }

    func testRefreshKeepsIDsAndOnlyReconcilesTheVisibleDirectoryAndEvents() async throws {
        let keep = try sample("visible/keep")
        let removed = try sample("visible/gone")
        try sample("other/existing")
        let index = DiskIndex(root: root)
        try await index.scan()
        let top = try await index.page()
        let folder = try XCTUnwrap(top.rows.first { $0.name == "visible" })
        let original = try await index.page(folder.id)
        let selection = try XCTUnwrap(original.rows.first { $0.name == "keep" })

        try fm.removeItem(at: removed)
        try sample("visible/keep", size: 96000)
        let newFile = try sample("visible/new")
        let nested = try sample("visible/sub/folder/child")
        let elsewhere = try sample("other/later")
        await index.refresh(folder.id, overview: false, changes: [])
        let page = try await index.page(folder.id)
        XCTAssertEqual(page.trail.last?.id, folder.id)
        XCTAssertEqual(page.rows.first { $0.path == keep.path }?.id, selection.id)
        XCTAssertEqual(Set(page.rows.map(\.name)), ["keep", "new", "sub"])
        XCTAssertEqual(page.trail.last?.bytes, try allocated(keep) + allocated(newFile) + allocated(nested))
        let untouched = try await index.page(query: "later")
        XCTAssertEqual(untouched.total, 0)

        await index.refresh(folder.id, overview: false, changes: [elsewhere.path])
        let synchronized = try await index.page(query: "later")
        XCTAssertEqual(synchronized.rows.first?.path, elsewhere.path)
        let fresh = DiskIndex(root: root)
        try await fresh.scan()
        let baseline = try await fresh.page()
        XCTAssertEqual(synchronized.stats.bytes, baseline.stats.bytes)
        XCTAssertEqual(synchronized.stats.objects, baseline.stats.objects)
        XCTAssertFalse(synchronized.needsRefresh)
    }

    func testBulkAndFallbackAgreeAcrossMultipleBuffers() throws {
        for i in 0..<410 { try sample("目录-\(i).txt", size: i) }
        let original = try sample(".hidden")
        try fm.linkItem(at: original, to: root.appendingPathComponent("duplicate"))
        try fm.createSymbolicLink(at: root.appendingPathComponent("loop"), withDestinationURL: root)
        try sample("nested/file")
        var s = stat()
        XCTAssertEqual(lstat(root.path, &s), 0)
        let bulk = DirectoryRead(path: root.path, id: 0, inode: s.st_ino)
        let fallback = DirectoryRead(path: root.path, id: 0, inode: s.st_ino)
        bulk.read(device: s.st_dev)
        fallback.read(device: s.st_dev, bulk: false)
        XCTAssertEqual(bulk.error, 0)
        XCTAssertEqual(fallback.error, 0)
        XCTAssertEqual(bulk.skipped, 0)
        XCTAssertEqual(fallback.skipped, 0)
        XCTAssertEqual(bulk.entries.count, 413)
        XCTAssertEqual(bulk.entries.filter(\.linked).count, 2)
        let expected = Dictionary(uniqueKeysWithValues: fallback.entries.map { ($0.name, $0) })
        XCTAssertEqual(Set(bulk.entries.map(\.name)), Set(expected.keys))
        for entry in bulk.entries {
            let other = try XCTUnwrap(expected[entry.name])
            XCTAssertEqual(entry.inode, other.inode)
            XCTAssertEqual(entry.directory, other.directory)
            XCTAssertEqual(entry.linked, other.linked)
            XCTAssertEqual(entry.modified, other.modified)
            XCTAssertEqual(entry.bytes, other.bytes)
        }
    }

    func testDeletionAdviceRespectsProtectedPathsAndCacheBoundaries() {
        let home = fm.homeDirectoryForCurrentUser.path
        func advice(_ path: String, folder: Bool = false) -> RemovalAdvice {
            .classify(path, isDirectory: folder, denied: false)
        }
        XCTAssertEqual(advice("/System/Library/Components", folder: true), .system)
        XCTAssertEqual(advice("/Applications/Xcode.app", folder: true), .uninstall)
        XCTAssertEqual(advice("/Applications/Xcode.app/Contents/Info.plist"), .system)
        XCTAssertEqual(advice(home + "/Library/Caches/my.app", folder: false), .cache)
        XCTAssertEqual(advice(home + "/Library/Application Support/Code/Cache/Cache_Data/a"), .cache)
        XCTAssertEqual(advice(home + "/Library/Application Support/Code/Cookies"), .managed)
        XCTAssertEqual(advice(home + "/Library/CloudStorage/Shared/doc"), .cloud)
        XCTAssertEqual(advice(home + "/.codex", folder: true), .tools)
        XCTAssertEqual(advice(home + "/Downloads/setup.dmg"), .installer)
        XCTAssertEqual(advice(home + "/Documents/setup.dmg"), .personal)
        XCTAssertEqual(RemovalAdvice.classify(home + "/Library/Caches", isDirectory: true, denied: true), .denied)
    }

    func testScopedCleanupNeverIncludesSiblingsOrEnclosingUnits() throws {
        let item = try sample("Caches/com.example/target/content")
        try sample("Caches/com.example/target-other/content")
        let scope = item.deletingLastPathComponent().path
        let scan = try oldCleaner.scan(running: [], open: [])
        let group = try XCTUnwrap(scan.groups.first)
        XCTAssertEqual(group.units.count, 2)
        let scoped = try oldCleaner.scan(running: [], open: [], scope: scope)
        XCTAssertEqual(scoped.groups.flatMap { $0.units.map(\.path) }, [scope])
        let child = try oldCleaner.scan(running: [], open: [], scope: item.path)
        XCTAssertTrue(child.groups.isEmpty)
        var moves = [String]()
        _ = oldCleaner.execute(scoped.groups, running: [], open: []) { moves.append($0.path) }
        XCTAssertEqual(moves, [scope])
    }
    func testUnreadableRootIsReported() async {
        do {
            try await DiskIndex(root: root.appendingPathComponent("missing")).scan()
            XCTFail("Missing root should never be a successful scan")
        } catch { XCTAssertEqual((error as NSError).domain, NSPOSIXErrorDomain) }
    }

    private var oldCleaner: Cleaner {
        Cleaner(library: root, temporary: root.appendingPathComponent("T"), now: Date().addingTimeInterval(8 * 86400))
    }
    func testCleanupPolicyAndRevalidation() throws {
        let selected = try sample("Caches/com.test.offline/cache/a")
        let busy = try sample("Caches/com.test.online/chunk")
        let changed = try sample("T/earlier")
        let external = try sample("Application Support/external/keep")
        try sample("Logs/DiagnosticReports/test.ips")
        try sample("Logs/DiagnosticReports/private.txt")
        try sample("T/linked/old")
        try fm.createSymbolicLink(at: root.appendingPathComponent("T/linked/link"), withDestinationURL: external)
        let fresh = try Cleaner(library: root, temporary: root.appendingPathComponent("T")).scan(running: [], open: [])
        XCTAssertTrue(fresh.groups.isEmpty)
        let cleaner = oldCleaner
        let scan = try cleaner.scan(running: ["com.test.online"], open: [])
        XCTAssertEqual(scan.groups.count, 4)
        XCTAssertEqual(scan.groups.first { $0.kind == .temporary }?.units.count, 1)
        XCTAssertEqual(scan.groups.filter(\.busy).first?.units.first?.path, busy.path)
        try Data([1,2,3]).write(to: changed)
        var moves = [String]()
        let report = cleaner.execute(scan.groups, running: [], open: []) { moves.append($0.path) }
        XCTAssertEqual(report.moved, 2)
        XCTAssertEqual(report.skipped, 2)
        XCTAssertTrue(moves.contains(selected.deletingLastPathComponent().path))
        XCTAssertFalse(moves.contains(changed.path))
        XCTAssertFalse(moves.contains(busy.path))
        XCTAssertEqual(try Data(contentsOf: external).count, 16384)
    }
    func testCleanupRejectsReplacedParentAndBusyItems() throws {
        let a = try sample("Caches/com.demo.app/file")
        let parent = a.deletingLastPathComponent()
        let cleaner = oldCleaner
        let groups = try cleaner.scan(running: [], open: []).groups
        XCTAssertEqual(groups.count, 1)
        XCTAssertEqual(cleaner.execute(groups, running: [], open: [a.path]) { _ in XCTFail() }.skipped, 1)
        let other = root.appendingPathComponent("other")
        try fm.moveItem(at: parent, to: other)
        try fm.createSymbolicLink(at: parent, withDestinationURL: other)
        XCTAssertEqual(cleaner.execute(groups, running: [], open: []) { _ in XCTFail() }.skipped, 1)
    }
    func testMemoryAndProcessSampling() {
        let m = MemorySample()
        XCTAssertGreaterThan(m.total, 0)
        XCTAssertGreaterThan(m.used, 0)
        XCTAssertLessThanOrEqual(m.used, m.total)
        XCTAssertTrue(ProcessInfoRow.current().contains { $0.pid == getpid() && $0.bytes > 0 })
    }
    func testGrowthIgnoresOldBytesAndDuplicateEvents() async throws {
        let file = try sample("folder/grow")
        let tracker = GrowthTracker(home: root.path)
        let change = FileChange(path: file.path, isFile: true, created: false)
        let initial = await tracker.record([change], threshold: 1)
        XCTAssertTrue(initial.isEmpty)
        try Data(repeating: 11, count: 160000).write(to: file)
        let next = await tracker.record([change, change], threshold: 1)
        XCTAssertEqual(next.count, 1)
        XCTAssertEqual(next.first?.path, root.appendingPathComponent("folder").path)
    }
    func testTreeMapConservation() {
        let sizes: [Int64] = [94, 31, 20, 17, 10, 3, 2, 1]
        let canvas = CGSize(width: 880, height: 320)
        let rects = BlockLayout.rectangles(weights: sizes, size: canvas)
        XCTAssertEqual(rects.count, sizes.count)
        for (i, r) in rects.enumerated() {
            XCTAssertEqual(r.width * r.height, canvas.width * canvas.height * Double(sizes[i]) / Double(sizes.reduce(0, +)), accuracy: 0.01)
            XCTAssertTrue(rects.dropFirst(i+1).allSatisfy { !r.insetBy(dx: 0.01, dy: 0.01).intersects($0) })
        }
    }
    func testReleaseFiltersWindowsAndWrongTags() throws {
        func url(_ tag: String, _ name: String) throws -> URL? {
            let json = try JSONSerialization.data(withJSONObject: ["tag_name": tag, "assets": [["name": name]]])
            return try JSONDecoder().decode(Release.self, from: json).newerDMG(than: "2.4.0")
        }
        XCTAssertNil(try url("v3.0.0", "Voluma.exe"))
        XCTAssertNil(try url("v2.4.0", "Voluma.dmg"))
        XCTAssertNil(try url("v2.5.0-beta", "Voluma.dmg"))
        XCTAssertEqual(try url("v2.10.0", "Voluma.dmg")?.host, "github.com")
    }
}

extension CoreTests {
    func testWebCacheBoundaries() throws {
        let profile = "Library/Application Support/Code"
        let cache = try sample(profile + "/Cache/Cache_Data/data_0")
        let gpu = try sample(profile + "/GPUCache/blob")
        let cookies = try sample(profile + "/Cookies")
        try sample(profile + "/Local Storage/token")
        try sample("Library/Application Support/Unlisted/Cache/Cache_Data/b")
        try sample(".cache/huggingface/model.gguf")
        let pip = try sample(".cache/pip/http-v2/a")
        let cleaner = Cleaner(library: root.appendingPathComponent("Library"), now: Date().addingTimeInterval(9 * 86400))
        let results = try cleaner.scan(running: [], open: [])
        XCTAssertEqual(Set(results.groups.flatMap { $0.units.map(\.path) }),
                       Set([cache.path, gpu.path, pip.deletingLastPathComponent().path]))
        let busy = try cleaner.scan(running: [], open: [cookies.path])
        XCTAssertEqual(busy.groups.filter(\.busy).count, 2)
        XCTAssertEqual(cleaner.execute(results.groups.filter { $0.kind == .web }, running: ["Code"], open: []) { _ in XCTFail() }.skipped, 2)
    }

    func testOverviewClassification() {
        XCTAssertEqual(FileGroup.classify("/Applications"), .apps)
        XCTAssertEqual(FileGroup.classify("/Library"), .system)
        XCTAssertEqual(FileGroup.classify("/Users/me/.codex"), .developer)
        XCTAssertEqual(FileGroup.classify("/Users/me/Library/Application Support"), .appData)
        XCTAssertEqual(FileGroup.classify("/Users/me/proj/VolumaApp.swift"), .developer)
        XCTAssertEqual(FileGroup.classify("/Users/me/Library/Application Support/Steam/steamapps"), .games)
    }

    func testLargeFileModeFiltersDirectoriesAndSparseFiles() async throws {
        let item = try sample("new/sparse")
        let handle = try FileHandle(forWritingTo: item)
        try handle.truncate(atOffset: 140_000_000)
        try handle.close()
        let index = DiskIndex(root: root)
        try await index.scan()
        let page = try await index.page(largeFiles: true)
        XCTAssertTrue(page.rows.isEmpty)
        XCTAssertLessThan(page.stats.bytes, 100_000_000)
    }

    func testReplacingRootWithLinkStopsUpdates() async throws {
        let original = root.appendingPathComponent("original")
        try sample("original/content")
        let external = try sample("external/hidden")
        let index = DiskIndex(root: original)
        try await index.scan()
        try fm.removeItem(at: original)
        try fm.createSymbolicLink(at: original, withDestinationURL: external.deletingLastPathComponent())
        await index.update([original.appendingPathComponent("hidden").path])
        let result = try await index.page(query: "hidden")
        XCTAssertEqual(result.total, 0)
        XCTAssertTrue(result.needsRefresh)
    }

    @MainActor
    func testEventStreamDetectsCreatedFile() async throws {
        let delivered = expectation(description: "FSEvents created item")
        let path = root.appendingPathComponent("event-test").path
        var observed = false
        let created = await FileEvents(roots: [root.path]) { batch, _ in
            if !observed && batch.contains(where: { $0.isFile && $0.path == path }) {
                observed = true
                delivered.fulfill()
            }
        }
        let stream = try XCTUnwrap(created)
        defer { withExtendedLifetime(stream) {} }
        try sample("event-test")
        await fulfillment(of: [delivered], timeout: 8)
    }
}
