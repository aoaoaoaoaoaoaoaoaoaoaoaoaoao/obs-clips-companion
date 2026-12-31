using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ObsClipsCompanion
{
    public static class ShortcutHelper
    {
        public static void CreateShortcut(string lnkPath, string targetExe, string workDir, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = targetExe;
            shortcut.WorkingDirectory = workDir;
            shortcut.IconLocation = targetExe + ",0";
            shortcut.Description = description;
            shortcut.Save();
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }

        public static void DeleteIfExists(string lnkPath)
        {
            try
            {
                if (File.Exists(lnkPath)) File.Delete(lnkPath);
            }
            catch { }
        }
    }
}
