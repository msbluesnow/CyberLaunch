using System.Runtime.InteropServices;
using System.Text;

namespace CyberLaunch.Platform.Shell;

internal readonly record struct ResolvedShellLink(
    string TargetPath,
    string Arguments,
    string WorkingDirectory);

internal static class ShellLinkResolver
{
    private const uint StgmRead = 0x00000000;
    private const uint SlgpRawPath = 0x00000004;

    public static ResolvedShellLink? TryResolve(string lnkPath)
    {
        if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath))
        {
            return null;
        }

        IShellLinkW? shellLink = null;
        IPersistFile? persistFile = null;

        try
        {
            shellLink = (IShellLinkW)new ShellLinkCoClass();
            persistFile = (IPersistFile)shellLink;
            persistFile.Load(lnkPath, StgmRead);

            var pathBuf = new StringBuilder(1024);
            shellLink.GetPath(pathBuf, pathBuf.Capacity, nint.Zero, 0);
            var targetPath = pathBuf.ToString().Trim();

            if (string.IsNullOrWhiteSpace(targetPath))
            {
                pathBuf.Clear();
                shellLink.GetPath(pathBuf, pathBuf.Capacity, nint.Zero, SlgpRawPath);
                targetPath = Environment.ExpandEnvironmentVariables(pathBuf.ToString().Trim());
            }

            var argsBuf = new StringBuilder(1024);
            shellLink.GetArguments(argsBuf, argsBuf.Capacity);
            var arguments = argsBuf.ToString().Trim();

            var dirBuf = new StringBuilder(1024);
            shellLink.GetWorkingDirectory(dirBuf, dirBuf.Capacity);
            var workingDir = dirBuf.ToString().Trim();

            return new ResolvedShellLink(targetPath, arguments, workingDir);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (persistFile is not null && Marshal.IsComObject(persistFile))
            {
                Marshal.ReleaseComObject(persistFile);
            }

            if (shellLink is not null && Marshal.IsComObject(shellLink))
            {
                Marshal.ReleaseComObject(shellLink);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, nint pfd, uint fFlags);
        void GetIDList(out nint ppidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out ushort pwHotkey);
        void SetHotkey(ushort wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(nint hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
