using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Light;

internal static class LidModuleInit
{
    [ModuleInitializer]
    internal static void Init()
    {
#if ANDROID
        try
        {
            File.WriteAllText(
                "/data/user/0/com.moonscar.auloader.debug/files/lid_module.txt",
                $"module init on thread {Thread.CurrentThread.ManagedThreadId}");
        }
        catch
        {
            // ignored
        }
#endif
    }
}

