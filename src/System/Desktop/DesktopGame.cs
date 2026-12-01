using Amiga;

namespace CopperOS.Desktop;

internal static class DesktopGame
{
    private const string Directory = "SYS:Games/Copperzoid";
    private const string Program = "SYS:Games/Copperzoid/Copperzoid";
    private const int SharedLock = -2;

    internal static bool IsInstalled(uint dos)
    {
        var executable = DesktopDos.Lock(dos, CString.ToUInt32(Program), SharedLock);
        if (executable == 0) return false;
        DesktopDos.Unlock(dos, executable);
        return true;
    }

    internal static bool Play(uint dos)
    {
        var directory = DesktopDos.Lock(dos, CString.ToUInt32(Directory), SharedLock);
        if (directory == 0) return false;
        var segment = DesktopDos.Load(dos, CString.ToUInt32(Program));
        if (segment == 0)
        {
            DesktopDos.Unlock(dos, directory);
            return false;
        }

        var previousDirectory = DesktopDos.SetProgramDirectory(dos, directory);
        var result = DesktopDos.Run(dos, segment, 16 * 1024, CString.ToUInt32("\n"), 1);
        DesktopDos.SetProgramDirectory(dos, previousDirectory);
        DesktopDos.Unload(dos, segment);
        DesktopDos.Unlock(dos, directory);
        return result == 0;
    }
}
