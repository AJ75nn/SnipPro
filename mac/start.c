// Starts .NET in place of the program that .NET makes for this. Variables in the environment could otherwise have it load
// a "profiler" or open a port for debuggers, and other programs would see the screen with the permission of SnipPro.
#include <dlfcn.h>
#include <libgen.h>
#include <limits.h>
#include <mach-o/dyld.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>

extern char **environ;

static int is_for_dotnet(const char *variable) {
    return !strncmp(variable, "DOTNET_", 7) || !strncmp(variable, "CORECLR_", 8) || !strncasecmp(variable, "COMPlus_", 8);
}

int main(void) {
    for (char **at = environ; *at;) {
        if (!is_for_dotnet(*at)) { at++; continue; }
        char *name = strndup(*at, strcspn(*at, "="));
        if (!name || unsetenv(name)) return 1;
        free(name);
        at = environ; // The list has moved.
    }
    if (setenv("DOTNET_EnableDiagnostics", "0", 1)) return 1;

    char found[PATH_MAX], self[PATH_MAX], copy[PATH_MAX], host[PATH_MAX], app[PATH_MAX];
    uint32_t size = sizeof found;
    if (_NSGetExecutablePath(found, &size) || !realpath(found, self)) return 1;
    strcpy(copy, self);
    const char *folder = dirname(copy);
    if (snprintf(host, sizeof host, "%s/libhostfxr.dylib", folder) >= (int)sizeof host || snprintf(app, sizeof app, "%s/SnipPro.dll", folder) >= (int)sizeof app) return 1;

    void *library = dlopen(host, RTLD_LAZY | RTLD_LOCAL);
    int (*run)(int, const char **, const char *, const char *, const char *) = library ? dlsym(library, "hostfxr_main_startupinfo") : NULL;
    if (!run) { fprintf(stderr, "%s\n", dlerror()); return 1; }
    // Without the arguments: some of them name libraries for .NET to load, and SnipPro has none of its own. Finder tells it about files in another way.
    return run(1, (const char *[]){ self, NULL }, self, folder, app);
}
