/* Independent ABI fixture. No FANUC SDK or network dependency. */
typedef unsigned short Handle;
__declspec(dllimport) unsigned long __stdcall GetCurrentThreadId(void);
#ifdef _M_IX86
#pragma comment(linker, "/export:dbi_test_state=_dbi_test_state@0")
#pragma comment(linker, "/export:cnc_allclibhndl3=_cnc_allclibhndl3@16")
#pragma comment(linker, "/export:cnc_freelibhndl=_cnc_freelibhndl@4")
#pragma comment(linker, "/export:cnc_sysinfo=_cnc_sysinfo@8")
#pragma comment(linker, "/export:cnc_statinfo=_cnc_statinfo@8")
#pragma comment(linker, "/export:cnc_acts=_cnc_acts@8")
#pragma comment(linker, "/export:cnc_actf=_cnc_actf@8")
#define API
#else
#define API __declspec(dllexport)
#endif

static unsigned long owner;
static int step;
static const Handle allocated = 0xff02;
API int __stdcall dbi_test_state(void) { return 71000 + step; }

static int matches(Handle h, int expected)
{
    return owner == GetCurrentThreadId() && h == allocated && step == expected;
}

API short __stdcall cnc_allclibhndl3(const char *host, unsigned short port, long timeout, Handle *h)
{
    const char address[] = "127.0.0.1";
    int i;
    for (i = 0; i < 10; i++) if (host[i] != address[i]) return -16;
    if (port != 8193 || timeout != 4 || step != 0) return -8;
    owner = GetCurrentThreadId();
    *h = allocated;
    step++;
    return 0;
}

API short __stdcall cnc_sysinfo(Handle h, unsigned char *p)
{
    static const unsigned char identity[] = {2,4,8,0,32,48,32,84,65,49,50,51,48,48,48,49,32,50};
    int i;
    if (!matches(h,1)) return -8;
    for (i = 0; i < 18; i++) p[i] = identity[i];
    step++;
    return 0;
}

API short __stdcall cnc_statinfo(Handle h, short *p)
{
    int i;
    if (!matches(h,2)) return -8;
    for (i = 0; i < 9; i++) p[i] = (short)i;
    p[8] = 24;
    step++;
    return 0;
}

API short __stdcall cnc_acts(Handle h, long *p)
{
    if (!matches(h,3)) return -8;
    p[0] = -1;
    p[1] = 2470;
    step++;
    return 0;
}

API short __stdcall cnc_actf(Handle h, long *p)
{
    if (matches(h,5)) { step++; return -16; }
    if (!matches(h,4)) return -8;
    p[0] = -1;
    p[1] = -123456;
    step++;
    return 0;
}

API short __stdcall cnc_freelibhndl(Handle h)
{
    if (!matches(h,6)) return -8;
    step++;
    return 0;
}
