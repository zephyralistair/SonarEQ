using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace SonarEQ
{
    // A per-user Startup-folder link. Existing user-created files never get replaced.
    internal enum StartupState { Off, Managed, External, Unavailable }

    internal sealed class StartupLink
    {
        const string Marker="Sonar EQ - start at sign-in (managed by Sonar EQ)";
        readonly string folder, exe;
        readonly Func<string,string,bool> isOurs;
        readonly Action<string,string> create;
        string PathName { get { return Path.Combine(folder,"SonarEQ.lnk"); } }

        internal StartupLink(string folder,string exe) : this(folder,exe,Matches,Create) {}
        internal StartupLink(string folder,string exe,Func<string,string,bool> match,Action<string,string> write)
        {
            this.folder=folder;
            this.exe=exe;
            isOurs=match;
            create=write;
        }

        internal StartupState Read()
        {
            if (String.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return StartupState.Unavailable;
            try {
                if (File.Exists(PathName)) {
                    if ((File.GetAttributes(PathName)&FileAttributes.ReparsePoint)!=0) return StartupState.External;
                    return isOurs(PathName,exe) ? StartupState.Managed : StartupState.External;
                }
                // Detect common shortcut names from the manual 0.1.0 setup, without opening other apps' links.
                if (Directory.EnumerateFiles(folder).Any(path=>{
                    string name=Path.GetFileName(path).Replace(" ","");
                    return name.StartsWith("SonarEQ",StringComparison.OrdinalIgnoreCase) &&
                        (name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase) ||
                         name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase));
                })) return StartupState.External;
                return StartupState.Off;
            } catch (Exception) { return StartupState.Unavailable; }
        }

        internal void Change(bool enable)
        {
            var before=Read();
            if (enable && before==StartupState.Off) {
                string tmp=Path.Combine(folder,"."+Guid.NewGuid().ToString("N")+".lnk");
                try {
                    create(tmp,exe);
                    File.Move(tmp,PathName); // never overwrite an existing entry
                } finally { if (File.Exists(tmp)) File.Delete(tmp); }
            } else if (!enable && before==StartupState.Managed) {
                File.Delete(PathName);
            }
            if (Read()!=(enable ? StartupState.Managed : StartupState.Off))
                throw new IOException(L.T("已有其他启动项或启动目录不可用。请检查 shell:startup。",
                    "Another entry exists or Startup is unavailable. Check shell:startup."));
        }

        static bool Matches(string file,string target)
        {
            var link=(ILink)new ShellLink();
            try {
                ((IPersistFile)link).Load(file,0);
                var description=new StringBuilder(256);
                link.GetDescription(description,description.Capacity);
                if (description.ToString()!=Marker) return false;
                var path=new StringBuilder(32768);
                link.GetPath(path,path.Capacity,IntPtr.Zero,4); // SLGP_RAWPATH, no Resolve
                var args=new StringBuilder(2048);
                link.GetArguments(args,args.Capacity);
                return String.Equals(path.ToString(),target,StringComparison.OrdinalIgnoreCase) && args.Length==0;
            } finally { Marshal.ReleaseComObject(link); }
        }

        static void Create(string file,string target)
        {
            var link=(ILink)new ShellLink();
            try {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetDescription(Marker);
                ((IPersistFile)link).Save(file,true);
            } finally { Marshal.ReleaseComObject(link); }
        }

        [ComImport,Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink {}

        // IShellLinkW. Method slots follow shobjidl_core.h, including unused methods.
        [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ILink
        {
            void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int length,IntPtr findData,uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder buffer,int length,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
            void Resolve(IntPtr hwnd,uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
