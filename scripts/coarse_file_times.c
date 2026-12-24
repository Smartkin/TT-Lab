// Rounds every file's write time down to a second (or COARSE_NS nanoseconds), the way Windows keeps them to its clock's tick: code telling a
// file written twice in a row by its length and write time then misses it every time, not now and then. TT Lab's 2 seconds for a file's write
// time to settle (AssetFileStamps.SameTickWindow) hold for ticks up to that. Linux only:
//   gcc -shared -fPIC -o /tmp/coarse_file_times.so scripts/coarse_file_times.c
//   LD_PRELOAD=/tmp/coarse_file_times.so dotnet test "TT Lab.sln" -c Release
#define _GNU_SOURCE
#include <dlfcn.h>
#include <stdlib.h>
#include <sys/stat.h>

static void coarsen(struct stat64 *file)
{
    const char *given = getenv("COARSE_NS");
    long long tick = given ? atoll(given) : 1000000000LL;
    long long time = file->st_mtim.tv_sec * 1000000000LL + file->st_mtim.tv_nsec;
    time -= time % tick;
    file->st_mtim.tv_sec = time / 1000000000LL;
    file->st_mtim.tv_nsec = time % 1000000000LL;
}

#define COARSE(name, type)                                          \
    int name(type file, struct stat64 *out)                         \
    {                                                               \
        static int (*real)(type, struct stat64 *);                  \
        if (!real) real = dlsym(RTLD_NEXT, #name);                  \
        int result = real(file, out);                               \
        if (result == 0) coarsen(out);                              \
        return result;                                              \
    }

COARSE(stat64, const char *)
COARSE(lstat64, const char *)
COARSE(fstat64, int)
