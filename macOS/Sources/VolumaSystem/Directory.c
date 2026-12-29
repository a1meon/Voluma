#include "VolumaSystem.h"
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <stddef.h>
#include <string.h>
#include <sys/attr.h>
#include <sys/vnode.h>
#include <unistd.h>

// Darwin packs attributes on 4-byte boundaries, with a type-specific tail.
// ATTR_CMN_RETURNED_ATTRS and ATTR_CMN_ERROR precede ATTR_CMN_NAME.
#pragma pack(push, 4)
struct Attributes {
    uint32_t length;
    attribute_set_t returned;
    uint32_t error;
    attrreference_t name;
    dev_t device;
    fsobj_type_t type;
    struct timespec modified;
    uint32_t flags;
    uint64_t inode;
    union {
        uint32_t mount;
        struct { uint32_t links; off_t allocated; } file;
    } tail;
};
#pragma pack(pop)

static bool read_one(int fd, const char *name, dev_t device, uint32_t *skipped, VEntryVisitor visit) {
    struct stat s;
    if (fstatat(fd, name, &s, AT_SYMLINK_NOFOLLOW) != 0) {
        ++*skipped;
        return true;
    }
    if (s.st_dev != device || (s.st_flags & SF_DATALESS) ||
        (!S_ISREG(s.st_mode) && !S_ISDIR(s.st_mode))) return true;
    return visit(name, S_ISDIR(s.st_mode), s.st_ino, s.st_mtimespec.tv_sec,
                 S_ISDIR(s.st_mode) ? 0 : s.st_blocks * 512, s.st_nlink > 1 && S_ISREG(s.st_mode));
}

static int read_bulk(int fd, dev_t device, uint32_t *skipped, VEntryVisitor visit) {
    struct attrlist fields = {
        .bitmapcount = ATTR_BIT_MAP_COUNT,
        .commonattr = ATTR_CMN_RETURNED_ATTRS | ATTR_CMN_ERROR | ATTR_CMN_NAME | ATTR_CMN_DEVID |
                      ATTR_CMN_OBJTYPE | ATTR_CMN_MODTIME | ATTR_CMN_FLAGS | ATTR_CMN_FILEID,
        .dirattr = ATTR_DIR_MOUNTSTATUS,
        .fileattr = ATTR_FILE_LINKCOUNT | ATTR_FILE_ALLOCSIZE
    };
    _Alignas(8) unsigned char data[32768];
    for (;;) {
        int count = getattrlistbulk(fd, &fields, data, sizeof(data), FSOPT_PACK_INVAL_ATTRS);
        if (count == 0) return 0;
        if (count < 0) {
            int e = errno;
            return (e == EINVAL || e == ENOSYS || e == ERANGE) ? ENOTSUP : e;
        }
        size_t offset = 0;
        for (int i = 0; i < count; ++i) {
            if (sizeof(data) - offset < offsetof(struct Attributes, device)) return ENOTSUP;
            const struct Attributes *r = (const void *)(data + offset);
            if (r->length < offsetof(struct Attributes, device) || r->length > sizeof(data) - offset ||
                r->length % 4 != 0) return ENOTSUP;
            offset += r->length;
            if (!(r->returned.commonattr & ATTR_CMN_NAME)) return ENOTSUP;
            int64_t at = (int64_t)offsetof(struct Attributes, name) + r->name.attr_dataoffset;
            size_t len = r->name.attr_length;
            if (at < (int64_t)offsetof(struct Attributes, device) || at >= r->length ||
                len < 2 || len > r->length - (size_t)at) return ENOTSUP;
            const char *name = (const char *)r + at;
            if (name[len-1] != '\0' || memchr(name, '/', len) ||
                !strcmp(name, ".") || !strcmp(name, "..")) return ENOTSUP;
            if ((r->returned.commonattr & ATTR_CMN_ERROR) && r->error != 0) {
                ++*skipped;
                continue;
            }
            const attrgroup_t required = fields.commonattr & ~ATTR_CMN_ERROR;
            if (at < (int64_t)offsetof(struct Attributes, tail) ||
                (r->returned.commonattr & required) != required) {
                if (!read_one(fd, name, device, skipped, visit)) return ECANCELED;
                continue;
            }
            if (r->device != device || (r->flags & SF_DATALESS)) continue;
            if (r->type == VDIR) {
                if (!(r->returned.dirattr & ATTR_DIR_MOUNTSTATUS) ||
                    at < (int64_t)(offsetof(struct Attributes, tail) + sizeof(uint32_t))) {
                    if (!read_one(fd, name, device, skipped, visit)) return ECANCELED;
                } else if (!(r->tail.mount & DIR_MNTSTATUS_MNTPOINT)) {
                    if (!visit(name, true, r->inode, r->modified.tv_sec, 0, false)) return ECANCELED;
                }
            } else if (r->type == VREG) {
                if ((r->returned.fileattr & fields.fileattr) != fields.fileattr ||
                    at < (int64_t)sizeof(struct Attributes)) {
                    if (!read_one(fd, name, device, skipped, visit)) return ECANCELED;
                } else if (!visit(name, false, r->inode, r->modified.tv_sec,
                                  r->tail.file.allocated, r->tail.file.links > 1)) return ECANCELED;
            }
        }
    }
}

int v_directory(const char *path, dev_t device, ino_t inode, bool bulk,
                uint32_t *skipped, VEntryVisitor visit) {
    *skipped = 0;
    int fd = open(path, O_RDONLY | O_DIRECTORY | O_NOFOLLOW_ANY | O_CLOEXEC);
    if (fd < 0) return errno;
    struct stat s;
    int error = 0;
    if (fstat(fd, &s) != 0) error = errno;
    else if (s.st_dev != device || s.st_ino != inode || (s.st_flags & SF_DATALESS)) error = ESTALE;
    else if (bulk) error = read_bulk(fd, device, skipped, visit);
    else {
        DIR *dir = fdopendir(fd);
        if (!dir) error = errno;
        else {
            for (;;) {
                errno = 0;
                struct dirent *entry = readdir(dir);
                if (!entry) { error = errno; break; }
                const char *name = entry->d_name;
                if (!strcmp(name, ".") || !strcmp(name, "..")) continue;
                if (!read_one(fd, name, device, skipped, visit)) { error = ECANCELED; break; }
            }
            closedir(dir);
            return error;
        }
    }
    close(fd);
    return error;
}
