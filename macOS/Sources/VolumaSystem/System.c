#include "VolumaSystem.h"
#include <errno.h>
#include <fts.h>
#include <libproc.h>
#include <mach/mach.h>
#include <stdlib.h>
#include <sys/resource.h>
#include <sys/sysctl.h>
#include <unistd.h>

int v_walk(const char *root, VVisitor visit) {
    char *paths[] = { (char *)root, NULL };
    FTS *tree = fts_open(paths, FTS_PHYSICAL | FTS_NOCHDIR | FTS_XDEV, NULL);
    if (!tree) return errno;
    int result = 0;
    dev_t device = 0;
    for (;;) {
        errno = 0;
        FTSENT *e = fts_read(tree);
        if (!e) { result = errno; break; }
        int32_t parent = e->fts_level ? (int32_t)e->fts_parent->fts_number : -1;
        if (!e->fts_level && e->fts_info != FTS_D && e->fts_info != FTS_DP) {
            result = e->fts_errno ? e->fts_errno : ENOTDIR;
            break;
        }
        int event;
        const struct stat *s = NULL;
        switch (e->fts_info) {
            case FTS_D:
            case FTS_F:
                s = e->fts_statp;
                if (!e->fts_level) device = s->st_dev;
                if (s->st_dev != device || (s->st_flags & SF_DATALESS)) {
                    if (e->fts_info == FTS_D) fts_set(tree, e, FTS_SKIP);
                    e->fts_number = -1;
                    event = V_SKIP;
                } else {
                    event = e->fts_info == FTS_D ? V_DIRECTORY : V_FILE;
                }
                break;
            case FTS_DP:
                if (e->fts_number < 0) continue;
                event = V_END;
                break;
            case FTS_DNR:
            case FTS_ERR:
            case FTS_NS:
            case FTS_DC:
                event = V_ERROR;
                break;
            default: event = V_SKIP; break; // symlinks, sockets, devices, ...
        }
        int32_t answer = visit(event, parent, (int32_t)e->fts_number, e->fts_name, s);
        if (answer == -2) { result = ECANCELED; break; }
        if (event == V_DIRECTORY) {
            e->fts_number = answer;
            if (answer == -1) fts_set(tree, e, FTS_SKIP);
        }
    }
    fts_close(tree);
    return result;
}

static void each_process(void (^visit)(pid_t)) {
    int size = proc_listpids(PROC_UID_ONLY, getuid(), NULL, 0) + 256 * sizeof(pid_t);
    pid_t *pids = malloc(size);
    if (!pids) return;
    int bytes = proc_listpids(PROC_UID_ONLY, getuid(), pids, size);
    for (int i = 0; i < bytes / (int)sizeof(pid_t); i++)
        if (pids[i] > 1) visit(pids[i]);
    free(pids);
}

void v_processes(VProcess visit) {
    each_process(^(pid_t pid) {
        char path[PROC_PIDPATHINFO_MAXSIZE] = {0};
        struct proc_bsdinfo bsd;
        struct rusage_info_v2 usage = {0};
        if (proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &bsd, sizeof(bsd)) != sizeof(bsd)
            || bsd.pbi_uid != getuid()) return;
        proc_pidpath(pid, path, sizeof(path));
        if (proc_pid_rusage(pid, RUSAGE_INFO_V2, (rusage_info_t *)&usage) == 0)
            visit(pid, bsd.pbi_ppid, path, usage.ri_phys_footprint);
    });
}

void v_open_paths(void (^visit)(pid_t, const char *)) {
    each_process(^(pid_t pid) {
        struct proc_vnodepathinfo cwd;
        if (proc_pidinfo(pid, PROC_PIDVNODEPATHINFO, 0, &cwd, sizeof(cwd)) == sizeof(cwd))
            visit(pid, cwd.pvi_cdir.vip_path);
        int size = proc_pidinfo(pid, PROC_PIDLISTFDS, 0, NULL, 0);
        if (size <= 0) return;
        size += 32 * sizeof(struct proc_fdinfo);
        struct proc_fdinfo *fds = malloc(size);
        if (!fds) return;
        int bytes = proc_pidinfo(pid, PROC_PIDLISTFDS, 0, fds, size);
        for (int i = 0; i < bytes / (int)sizeof(*fds); ++i) {
            if (fds[i].proc_fdtype != PROX_FDTYPE_VNODE) continue;
            struct vnode_fdinfowithpath file;
            if (proc_pidfdinfo(pid, fds[i].proc_fd, PROC_PIDFDVNODEPATHINFO,
                               &file, sizeof(file)) == sizeof(file))
                visit(pid, file.pvip.vip_path);
        }
        free(fds);
    });
}

VMemory v_memory(void) {
    VMemory m = {0};
    size_t size = sizeof(m.total);
    sysctlbyname("hw.memsize", &m.total, &size, NULL, 0);
    size = sizeof(m.pressure);
    sysctlbyname("kern.memorystatus_vm_pressure_level", &m.pressure, &size, NULL, 0);
    struct xsw_usage swap = {0};
    size = sizeof(swap);
    if (sysctlbyname("vm.swapusage", &swap, &size, NULL, 0) == 0) m.swap = swap.xsu_used;
    mach_port_t host = mach_host_self();
    vm_statistics64_data_t vm;
    mach_msg_type_number_t count = HOST_VM_INFO64_COUNT;
    if (host_statistics64(host, HOST_VM_INFO64, (host_info64_t)&vm, &count) == KERN_SUCCESS) {
        uint64_t page = (uint64_t)getpagesize();
        m.wired = page * vm.wire_count;
        m.compressed = page * vm.compressor_page_count;
        // Anonymous pages exclude the file-backed cache. This is an estimate.
        uint64_t anon = vm.internal_page_count > vm.purgeable_count
            ? vm.internal_page_count - vm.purgeable_count : 0;
        m.used = anon * page + m.wired + m.compressed;
        if (m.used > m.total) m.used = m.total;
    }
    mach_port_deallocate(mach_task_self(), host);
    return m;
}
