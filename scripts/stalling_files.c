// Blocks one thread for STALL_MS (600) milliseconds now and then as it opens or renames a file of a test's folder ("/tmp/TT Lab ..."), about
// every STALL_GAP (1000) milliseconds, the way the Windows CI runner's disk does. What TT Lab does half a second after something changed
// then runs in the middle of tests. Which files it hits changes with STALL_SEED and every run, so run the tests more than once. Linux only:
//   gcc -shared -fPIC -o /tmp/stalling_files.so scripts/stalling_files.c
//   LD_PRELOAD=/tmp/stalling_files.so dotnet test "TT Lab.sln" -c Release
#define _GNU_SOURCE
#include <dlfcn.h>
#include <fcntl.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

static int stall_ms, stall_gap;
static _Atomic unsigned seed;
static _Atomic long long next_stall;

static int setting(const char *name, int otherwise)
{
    const char *given = getenv(name);
    return given ? atoi(given) : otherwise;
}

__attribute__((constructor)) static void read_settings(void)
{
    stall_ms = setting("STALL_MS", 600);
    stall_gap = setting("STALL_GAP", 1000);
    seed = setting("STALL_SEED", 1) * 7919u + getpid();
    if (stall_gap < 1) stall_gap = 1;
}

static long long now_ms(void)
{
    struct timespec time;
    clock_gettime(CLOCK_MONOTONIC, &time);
    return time.tv_sec * 1000LL + time.tv_nsec / 1000000;
}

static void stall(const char *path)
{
    if (!path || strncmp(path, "/tmp/TT Lab ", 12) != 0) return;

    long long now = now_ms(), next = next_stall;
    unsigned state = atomic_fetch_add(&seed, 1);
    // One file in 20, so it isn't always the first one a test opens after the gap
    if (now < next || rand_r(&state) % 20 != 0) return;

    if (atomic_compare_exchange_strong(&next_stall, &next, now + stall_ms + stall_gap / 2 + rand_r(&state) % stall_gap))
    {
        usleep(stall_ms * 1000);
    }
}

#define STALL_OPEN(name)                                            \
    int name(const char *path, int flags, ...)                      \
    {                                                               \
        static int (*real)(const char *, int, ...);                 \
        if (!real) real = dlsym(RTLD_NEXT, #name);                  \
        mode_t mode = 0;                                            \
        if (flags & (O_CREAT | O_TMPFILE))                          \
        {                                                           \
            va_list arguments;                                      \
            va_start(arguments, flags);                             \
            mode = va_arg(arguments, mode_t);                       \
            va_end(arguments);                                      \
        }                                                           \
        stall(path);                                                \
        return real(path, flags, mode);                             \
    }

STALL_OPEN(open)
STALL_OPEN(open64)

int rename(const char *from, const char *to)
{
    static int (*real)(const char *, const char *);
    if (!real) real = dlsym(RTLD_NEXT, "rename");
    stall(from);
    return real(from, to);
}
