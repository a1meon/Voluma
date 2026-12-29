#pragma once
#include <stdint.h>
#include <stdbool.h>
#include <sys/types.h>
#include <sys/stat.h>

// Return a nonnegative node id, -1 to skip descendants or -2 to cancel.
// On exit and error the id is the return value from the directory's entry.
enum { V_FILE, V_DIRECTORY, V_END, V_ERROR, V_SKIP };
typedef int32_t (^VVisitor)(int event, int32_t parent, int32_t id,
                            const char *name, const struct stat *info);
int v_walk(const char *root, VVisitor visit);
typedef void (^VProcess)(pid_t pid, pid_t parent, const char *path, uint64_t footprint);
void v_processes(VProcess visit);
void v_open_paths(void (^visit)(pid_t pid, const char *path));
typedef struct {
    uint64_t total, used, wired, compressed, swap;
    int pressure;
} VMemory;
VMemory v_memory(void);

// Read one directory without following symlinks or crossing mounts. If a bulk
// read returns ENOTSUP, discard its output and retry with bulk=false.
typedef bool (^VEntryVisitor)(const char *name, bool directory, ino_t inode,
                              int64_t modified, int64_t allocated, bool linked);
int v_directory(const char *path, dev_t device, ino_t inode, bool bulk,
                uint32_t *skipped, VEntryVisitor visit);
