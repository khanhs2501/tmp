using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinSpeedOptimizer
{
    internal sealed class StartupEntry
    {
        public string Name;
        public string Command;
        public string ScopeLabel;
        public RegistryKey RootHive;
        public string SubKeyPath;
        public string DisabledSubKeyPath;
        public bool IsEnabled;
        public bool IsProtected;
    }

    internal sealed class ActiveUserTarget
    {
        public string Sid;
        public string AccountName;
    }

    internal static class NativeMethods
    {
        public const uint DRIVE_FIXED = 3;
        public const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
        public const uint TOKEN_QUERY = 0x0008;
        public const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        public const uint SE_PRIVILEGE_ENABLED = 0x00000002;
        public const int SystemMemoryListInformation = 80;
        public const int MemoryEmptyWorkingSets = 2;
        public const int MemoryPurgeStandbyList = 4;

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);
        public const uint WM_SETTINGCHANGE = 0x001A;
        public const uint SMTO_ABORTIFHUNG = 0x0002;
        public const uint SPI_SETMENUANIMATION = 0x1003;
        public const uint SPI_SETCOMBOBOXANIMATION = 0x1005;
        public const uint SPI_SETLISTBOXSMOOTHSCROLLING = 0x1007;
        public const uint SPI_SETTOOLTIPANIMATION = 0x1017;
        public const uint SPI_SETCLIENTAREAANIMATION = 0x1043;
        public const uint SPI_SETFONTSMOOTHING = 0x004B;
        public const uint SPIF_UPDATEINIFILE = 0x01;
        public const uint SPIF_SENDCHANGE = 0x02;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX() { this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        public struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public LUID Luid; public uint Attributes; }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("ntdll.dll")]
        public static extern int NtSetSystemInformation(int SystemInformationClass, ref int SystemInformation, int SystemInformationLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool LookupPrivilegeValueW(string lpSystemName, string lpName, out LUID lpLuid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, [MarshalAs(UnmanagedType.Bool)] bool DisableAllPrivileges, ref TOKEN_PRIVILEGES NewState, uint BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetDriveTypeW(string lpRootPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint QueryDosDeviceW(string lpDeviceName, StringBuilder lpTargetPath, int ucchMax);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetFileAttributesW(string lpFileName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();
    }

    internal static class OptimizerCore
    {
        public const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string UltimatePerfGuid = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        public const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

        public static bool IsStrictlyLocalFixedDrive(string driveRoot)
        {
            if (string.IsNullOrEmpty(driveRoot)) return false;
            string root = driveRoot.Replace('/', '\\');
            if (!root.EndsWith("\\", StringComparison.Ordinal)) root += "\\";
            if (root.Length != 3 || !char.IsLetter(root[0]) || root[1] != ':' || root[2] != '\\') return false;

            try { DriveInfo di = new DriveInfo(root); if (di.DriveType != DriveType.Fixed || !di.IsReady) return false; }
            catch { return false; }

            if (NativeMethods.GetDriveTypeW(root) != NativeMethods.DRIVE_FIXED) return false;
            StringBuilder targetBuf = new StringBuilder(1024);
            if (NativeMethods.QueryDosDeviceW(root.Substring(0, 2), targetBuf, targetBuf.Capacity) == 0) return false;
            string nt = targetBuf.ToString();
            if (nt.IndexOf("LanmanRedirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nt.IndexOf("WebDavRedirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nt.IndexOf(@"\Device\Mup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nt.IndexOf(@"\Device\RdpDr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nt.IndexOf(@"\UNC\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nt.IndexOf("Redirector", StringComparison.OrdinalIgnoreCase) >= 0) return false;

            uint attrs = NativeMethods.GetFileAttributesW(@"\\?\" + root);
            return attrs != NativeMethods.INVALID_FILE_ATTRIBUTES && (attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) == 0;
        }

        public static List<string> GetLocalFixedDrives()
        {
            List<string> list = new List<string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                if (IsStrictlyLocalFixedDrive(d.RootDirectory.FullName)) list.Add(d.RootDirectory.FullName);
            return list;
        }

        public static List<ActiveUserTarget> ResolveTargetUserHives()
        {
            List<ActiveUserTarget> targets = new List<ActiveUserTarget>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                Process[] exps = Process.GetProcessesByName("explorer");
                for (int i = 0; i < exps.Length; i++)
                {
                    IntPtr hTok = IntPtr.Zero;
                    try
                    {
                        if (NativeMethods.OpenProcessToken(exps[i].Handle, NativeMethods.TOKEN_QUERY, out hTok))
                        {
                            using (WindowsIdentity id = new WindowsIdentity(hTok))
                            {
                                if (id.User != null && seen.Add(id.User.Value) && HiveExists(id.User.Value))
                                {
                                    ActiveUserTarget t = new ActiveUserTarget();
                                    t.Sid = id.User.Value;
                                    t.AccountName = id.Name;
                                    targets.Add(t);
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (hTok != IntPtr.Zero) NativeMethods.CloseHandle(hTok);
                        try { exps[i].Dispose(); } catch { }
                    }
                }
            }
            catch { }

            try
            {
                foreach (string sid in Registry.Users.GetSubKeyNames())
                {
                    if (sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) && !sid.StartsWith("S-1-12-1-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(sid))
                    {
                        ActiveUserTarget t = new ActiveUserTarget();
                        t.Sid = sid;
                        try { t.AccountName = ((NTAccount)(new SecurityIdentifier(sid)).Translate(typeof(NTAccount))).Value; }
                        catch { t.AccountName = sid; }
                        targets.Add(t);
                    }
                }
            }
            catch { }
            return targets;
        }

        private static bool HiveExists(string sid)
        {
            try { using (RegistryKey k = Registry.Users.OpenSubKey(sid, false)) return k != null; }
            catch { return false; }
        }

        public static long BoostRamNow(out int trimmedProcesses)
        {
            trimmedProcesses = 0;
            NativeMethods.MEMORYSTATUSEX before = new NativeMethods.MEMORYSTATUSEX();
            NativeMethods.GlobalMemoryStatusEx(before);

            EnablePrivilege("SeProfileSingleProcessPrivilege");
            EnablePrivilege("SeIncreaseQuotaPrivilege");

            Process[] procs = Process.GetProcesses();
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    if (procs[i].Id > 4 && NativeMethods.EmptyWorkingSet(procs[i].Handle)) trimmedProcesses++;
                }
                catch { }
                finally { try { procs[i].Dispose(); } catch { } }
            }

            try
            {
                int cmd1 = NativeMethods.MemoryEmptyWorkingSets;
                NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmd1, sizeof(int));
                int cmd2 = NativeMethods.MemoryPurgeStandbyList;
                NativeMethods.NtSetSystemInformation(NativeMethods.SystemMemoryListInformation, ref cmd2, sizeof(int));
            }
            catch { }

            Thread.Sleep(300);
            NativeMethods.MEMORYSTATUSEX after = new NativeMethods.MEMORYSTATUSEX();
            NativeMethods.GlobalMemoryStatusEx(after);
            long diff = (long)after.ullAvailPhys - (long)before.ullAvailPhys;
            return diff > 0 ? diff : 0;
        }

        public static void ApplyPowerPlan()
        {
            bool hasBat = false;
            try { hasBat = SystemInformation.PowerStatus.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery; } catch { }
            string target = HighPerfGuid;

            if (!hasBat)
            {
                string listOut = RunCapture("powercfg.exe", "/list");
                string ult = FindPlanGuid(listOut, "Ultimate Performance");
                if (string.IsNullOrEmpty(ult))
                {
                    ult = ExtractGuid(RunCapture("powercfg.exe", "-duplicatescheme " + UltimatePerfGuid));
                }
                if (!string.IsNullOrEmpty(ult)) target = ult;
            }

            if (RunSilent("powercfg.exe", "/setactive " + target) != 0)
            {
                RunSilent("powercfg.exe", "-duplicatescheme " + HighPerfGuid);
                RunSilent("powercfg.exe", "/setactive " + HighPerfGuid);
            }
        }

        public static void ApplyVisualSpeed(List<ActiveUserTarget> targets)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                string s = targets[i].Sid;
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0);
                SetUserStr(s, @"Control Panel\Desktop", "MenuShowDelay", "20");
                SetUserStr(s, @"Control Panel\Desktop", "FontSmoothing", "2");
                SetUserStr(s, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "IconsOnly", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ExtendedUIHoverTime", 40);
            }

            try
            {
                uint f = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETMENUANIMATION, 0, IntPtr.Zero, f);
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETCOMBOBOXANIMATION, 0, IntPtr.Zero, f);
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETLISTBOXSMOOTHSCROLLING, 0, IntPtr.Zero, f);
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETTOOLTIPANIMATION, 0, IntPtr.Zero, f);
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETCLIENTAREAANIMATION, 0, IntPtr.Zero, f);
                NativeMethods.SystemParametersInfoW(NativeMethods.SPI_SETFONTSMOOTHING, 1, IntPtr.Zero, f);
                IntPtr res;
                NativeMethods.SendMessageTimeoutW(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", NativeMethods.SMTO_ABORTIFHUNG, 1000, out res);
            }
            catch { }
        }

        public static void ApplyBackgroundAndTelemetry(List<ActiveUserTarget> targets)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                string s = targets[i].Sid;
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", 2);
                SetUserDword(s, @"System\GameConfigStore", "GameDVR_Enabled", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);

                string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                SetUserDword(s, cdm, "SystemPaneSuggestionsEnabled", 0);
                SetUserDword(s, cdm, "SubscribedContent-338388Enabled", 0);
                SetUserDword(s, cdm, "SubscribedContent-338389Enabled", 0);
                SetUserDword(s, cdm, "SubscribedContent-338393Enabled", 0);
                SetUserDword(s, cdm, "SoftLandingEnabled", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0);
            }

            SetMachineDword(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1);
            SetMachineDword(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1);
            RunSilent("sc.exe", "config DiagTrack start= demand");
            try
            {
                using (ServiceController sc = new ServiceController("DiagTrack"))
                {
                    if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(4)); }
                }
            }
            catch { }
        }

        public static void ApplySsdTrimAndCpuPriority()
        {
            SetMachineDword(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 10);
            SetMachineStr(@"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "4000");
            RunSilent("fsutil.exe", "behavior set DisableDeleteNotify 0");
            RunSilent("ipconfig.exe", "/flushdns");

            foreach (string dr in GetLocalFixedDrives())
            {
                RunSilent("defrag.exe", dr.Substring(0, 2) + " /L");
            }
        }

        public static void SaveBackupIfMissing(List<ActiveUserTarget> targets)
        {
            try
            {
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (string.IsNullOrEmpty(pd) || !IsStrictlyLocalFixedDrive(Path.GetPathRoot(pd))) return;
                string p = Path.Combine(Path.Combine(pd, "WinSpeedOptimizer"), "backup_defaults.ini");
                if (File.Exists(p)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                string g = ExtractGuid(RunCapture("powercfg.exe", "/getactivescheme")) ?? BalancedGuid;
                int tr = ReadUserDword(targets, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1);
                File.WriteAllText(p, "OriginalPowerGuid=" + g + "\r\nEnableTransparency=" + tr + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static void RestoreDefaults(List<ActiveUserTarget> targets)
        {
            string plan = BalancedGuid;
            int tr = 1;
            try
            {
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string p = Path.Combine(Path.Combine(pd, "WinSpeedOptimizer"), "backup_defaults.ini");
                if (File.Exists(p))
                {
                    foreach (string line in File.ReadAllLines(p, Encoding.UTF8))
                    {
                        if (line.StartsWith("OriginalPowerGuid=", StringComparison.OrdinalIgnoreCase)) plan = line.Substring(18).Trim();
                        else if (line.StartsWith("EnableTransparency=", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.Substring(19).Trim(), out tr);
                    }
                }
            }
            catch { }

            RunSilent("powercfg.exe", "/setactive " + plan);
            for (int i = 0; i < targets.Count; i++)
            {
                string s = targets[i].Sid;
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", tr);
                SetUserStr(s, @"Control Panel\Desktop", "MenuShowDelay", "400");
                SetUserStr(s, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1");
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 1);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", 1);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", 1);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 1);
                SetUserDword(s, @"System\GameConfigStore", "GameDVR_Enabled", 1);
                SetUserDword(s, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1);
            }

            SetMachineDword(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 20);
            SetMachineStr(@"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "5000");
            DelMachineVal(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
            DelMachineVal(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures");
            RunSilent("sc.exe", "config DiagTrack start= auto");

            IntPtr res;
            NativeMethods.SendMessageTimeoutW(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", NativeMethods.SMTO_ABORTIFHUNG, 1000, out res);
        }

        public static List<StartupEntry> CollectStartupEntries(List<ActiveUserTarget> targets)
        {
            List<StartupEntry> list = new List<StartupEntry>();
            ReadRunPair(list, Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run_DisabledByOptimizer", "Hệ thống (x64)");
            ReadRunPair(list, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run_DisabledByOptimizer", "Hệ thống (x86)");
            for (int i = 0; i < targets.Count; i++)
            {
                ReadRunPair(list, Registry.Users, targets[i].Sid + @"\Software\Microsoft\Windows\CurrentVersion\Run", targets[i].Sid + @"\Software\Microsoft\Windows\CurrentVersion\Run_DisabledByOptimizer", "User: " + targets[i].AccountName);
            }
            return list;
        }

        private static void ReadRunPair(List<StartupEntry> list, RegistryKey root, string active, string disabled, string scope)
        {
            ReadRunSingle(list, root, active, disabled, scope, true);
            ReadRunSingle(list, root, disabled, active, scope, false);
        }

        private static void ReadRunSingle(List<StartupEntry> list, RegistryKey root, string readPath, string otherPath, string scope, bool enabled)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(readPath, false))
                {
                    if (k == null) return;
                    foreach (string n in k.GetValueNames())
                    {
                        if (string.IsNullOrEmpty(n)) continue;
                        string cmd = Convert.ToString(k.GetValue(n, string.Empty));
                        StartupEntry e = new StartupEntry();
                        e.Name = n; e.Command = cmd; e.ScopeLabel = scope; e.RootHive = root;
                        e.SubKeyPath = enabled ? readPath : otherPath;
                        e.DisabledSubKeyPath = enabled ? otherPath : readPath;
                        e.IsEnabled = enabled;
                        e.IsProtected = IsKeepRecommended(n, cmd);
                        list.Add(e);
                    }
                }
            }
            catch { }
        }

        private static bool IsKeepRecommended(string n, string c)
        {
            string s = (n + " " + c).ToLowerInvariant();
            string[] kw = new string[] { "securityhealth", "defender", "unikey", "evkey", "vietkey", "realtek", "igfx", "intel", "nvidia", "amd", "synaptics", "elan", "kaspersky", "eset", "trendmicro", "crowdstrike", "sophos", "symantec" };
            for (int i = 0; i < kw.Length; i++) if (s.IndexOf(kw[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static bool ToggleStartup(StartupEntry e)
        {
            try
            {
                string src = e.IsEnabled ? e.SubKeyPath : e.DisabledSubKeyPath;
                string dst = e.IsEnabled ? e.DisabledSubKeyPath : e.SubKeyPath;
                using (RegistryKey sk = e.RootHive.OpenSubKey(src, true))
                {
                    if (sk == null) return false;
                    object v = sk.GetValue(e.Name);
                    if (v == null) return false;
                    RegistryValueKind vk = sk.GetValueKind(e.Name);
                    using (RegistryKey dk = e.RootHive.CreateSubKey(dst)) { dk.SetValue(e.Name, v, vk); }
                    sk.DeleteValue(e.Name, false);
                }
                return true;
            }
            catch { return false; }
        }

        public static string GetPowerPlanName()
        {
            string o = RunCapture("powercfg.exe", "/getactivescheme");
            int lp = o.IndexOf('(');
            int rp = o.LastIndexOf(')');
            if (lp >= 0 && rp > lp) return o.Substring(lp + 1, rp - lp - 1).Trim();
            return string.IsNullOrEmpty(o) ? "Balanced" : o.Trim();
        }

        public static int ReadUserDword(List<ActiveUserTarget> targets, string sub, string name, int defVal)
        {
            try
            {
                if (targets.Count > 0)
                {
                    using (RegistryKey k = Registry.Users.OpenSubKey(targets[0].Sid + "\\" + sub, false))
                        if (k != null && k.GetValue(name) != null) return Convert.ToInt32(k.GetValue(name));
                }
                using (RegistryKey k2 = Registry.CurrentUser.OpenSubKey(sub, false))
                    if (k2 != null && k2.GetValue(name) != null) return Convert.ToInt32(k2.GetValue(name));
            }
            catch { }
            return defVal;
        }

        private static void SetUserDword(string sid, string sub, string n, int v) { try { using (RegistryKey k = Registry.Users.CreateSubKey(sid + "\\" + sub)) if (k != null) k.SetValue(n, v, RegistryValueKind.DWord); } catch { } }
        private static void SetUserStr(string sid, string sub, string n, string v) { try { using (RegistryKey k = Registry.Users.CreateSubKey(sid + "\\" + sub)) if (k != null) k.SetValue(n, v, RegistryValueKind.String); } catch { } }
        private static void SetMachineDword(string sub, string n, int v) { try { using (RegistryKey k = Registry.LocalMachine.CreateSubKey(sub)) if (k != null) k.SetValue(n, v, RegistryValueKind.DWord); } catch { } }
        private static void SetMachineStr(string sub, string n, string v) { try { using (RegistryKey k = Registry.LocalMachine.CreateSubKey(sub)) if (k != null) k.SetValue(n, v, RegistryValueKind.String); } catch { } }
        private static void DelMachineVal(string sub, string n) { try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(sub, true)) if (k != null) k.DeleteValue(n, false); } catch { } }

        private static bool EnablePrivilege(string name)
        {
            IntPtr hTok = IntPtr.Zero;
            try
            {
                if (!NativeMethods.OpenProcessToken(Process.GetCurrentProcess().Handle, NativeMethods.TOKEN_ADJUST_PRIVILEGES | NativeMethods.TOKEN_QUERY, out hTok)) return false;
                NativeMethods.LUID luid;
                if (!NativeMethods.LookupPrivilegeValueW(null, name, out luid)) return false;
                NativeMethods.TOKEN_PRIVILEGES tp = new NativeMethods.TOKEN_PRIVILEGES();
                tp.PrivilegeCount = 1; tp.Luid = luid; tp.Attributes = NativeMethods.SE_PRIVILEGE_ENABLED;
                return NativeMethods.AdjustTokenPrivileges(hTok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch { return false; }
            finally { if (hTok != IntPtr.Zero) NativeMethods.CloseHandle(hTok); }
        }

        private static string FindPlanGuid(string text, string kw)
        {
            if (string.IsNullOrEmpty(text)) return null;
            foreach (string l in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                if (l.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) { string g = ExtractGuid(l); if (!string.IsNullOrEmpty(g)) return g; }
            return null;
        }

        private static string ExtractGuid(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value : null;
        }

        private static string RunCapture(string fn, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(fn, args);
                psi.UseShellExecute = false; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi)) { string s = p.StandardOutput.ReadToEnd(); p.WaitForExit(8000); return s; }
            }
            catch { return string.Empty; }
        }

        private static int RunSilent(string fn, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(fn, args);
                psi.UseShellExecute = false; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true; psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(25000); return p.ExitCode; }
            }
            catch { return -1; }
        }
    }

    internal sealed class SpeedForm : Form
    {
        private readonly string AdminAccount;
        private readonly List<ActiveUserTarget> Targets;

        private Label lblRamStat;
        private Label lblPowerStat;
        private Label lblUiStat;
        private CheckBox chkRam;
        private CheckBox chkPower;
        private CheckBox chkVisual;
        private CheckBox chkBackground;
        private CheckBox chkSsdTrim;
        private ProgressBar progressBar;
        private Label lblStatus;
        private Button btnApply;
        private Button btnRestore;
        private Button btnQuickRam;
        private ListView lvStartup;
        private Button btnToggleStartup;
        private Panel footerBar;
        private Label lblFooter;
        private bool isBusy = false;

        public Button DebugQuickRamButton { get { return btnQuickRam; } }
        public Button DebugApplyButton { get { return btnApply; } }
        public Button DebugRestoreButton { get { return btnRestore; } }
        public Panel DebugFooterBar { get { return footerBar; } }
        public Label DebugFooterLabel { get { return lblFooter; } }

        public SpeedForm(string adminAcc, List<ActiveUserTarget> targets)
        {
            AdminAccount = adminAcc;
            Targets = targets;
            BuildUi();
            RefreshLiveMetrics();
            RefreshStartupList();
        }

        private void BuildUi()
        {
            this.SuspendLayout();
            this.Text = "WinSpeedOptimizer — Tối Ưu Hóa & Tăng Tốc Máy Trạm (Administrator)";
            this.Size = new Size(940, 680);
            this.MinimumSize = new Size(880, 620);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(244, 246, 250);
            this.Font = new Font("Segoe UI", 9.5f);

            string userNames = Targets.Count > 0 ? Targets[0].AccountName : AdminAccount;

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = Color.FromArgb(15, 23, 42);
            header.Padding = new Padding(20, 10, 20, 8);

            Label lblTitle = new Label();
            lblTitle.UseMnemonic = false;
            lblTitle.Text = "TỐI ƯU HÓA & TĂNG TỐC MÁY TRẠM WINDOWS";
            lblTitle.Font = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 30;

            Label lblSub = new Label();
            lblSub.UseMnemonic = false;
            lblSub.Text = "Admin: " + AdminAccount + "   •   Hồ sơ User được tăng tốc: " + userNames + "   •   Cô lập 100% máy cục bộ";
            lblSub.Font = new Font("Segoe UI", 9f);
            lblSub.ForeColor = Color.FromArgb(56, 189, 248);
            lblSub.Dock = DockStyle.Fill;
            lblSub.TextAlign = ContentAlignment.MiddleLeft;

            header.Controls.Add(lblSub);
            header.Controls.Add(lblTitle);

            // Exclusive Copyright Footer Strip (Chân trang bản quyền)
            footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 32;
            footerBar.BackColor = Color.FromArgb(15, 23, 42);

            Panel footerAccent = new Panel();
            footerAccent.Dock = DockStyle.Top;
            footerAccent.Height = 2;
            footerAccent.BackColor = Color.FromArgb(56, 189, 248);

            lblFooter = new Label();
            lblFooter.UseMnemonic = false;
            lblFooter.Dock = DockStyle.Fill;
            lblFooter.TextAlign = ContentAlignment.MiddleCenter;
            lblFooter.Text = "© 2027 Nguyễn Duy Khánh. All rights reserved.";
            lblFooter.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            lblFooter.ForeColor = Color.FromArgb(226, 232, 240);
            footerBar.Controls.Add(lblFooter);
            footerBar.Controls.Add(footerAccent);

            // Top Live Metrics Strip
            Panel statsPanel = new Panel();
            statsPanel.Dock = DockStyle.Top;
            statsPanel.Height = 92;
            statsPanel.Padding = new Padding(18, 10, 18, 8);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 3;
            grid.RowCount = 1;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Panel ramCard = CreateRamCard("BỘ NHỚ RAM HIỆN TẠI", out lblRamStat, out btnQuickRam);
            grid.Controls.Add(ramCard, 0, 0);
            grid.Controls.Add(CreateCard("CHẾ ĐỘ NGUỒN CPU", out lblPowerStat, Color.FromArgb(30, 41, 59)), 1, 0);
            grid.Controls.Add(CreateCard("HIỆU ỨNG MỜ & APP NỀN", out lblUiStat, Color.FromArgb(217, 119, 6)), 2, 0);
            statsPanel.Controls.Add(grid);

            // Bottom Progress Bar
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 58;
            bottom.BackColor = Color.White;
            bottom.Padding = new Padding(18, 6, 18, 6);

            Panel topBorder = new Panel();
            topBorder.Dock = DockStyle.Top;
            topBorder.Height = 1;
            topBorder.BackColor = Color.FromArgb(226, 232, 240);

            TableLayoutPanel bottomTbl = new TableLayoutPanel();
            bottomTbl.Dock = DockStyle.Fill;
            bottomTbl.ColumnCount = 1;
            bottomTbl.RowCount = 2;
            bottomTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = new Padding(0, 2, 0, 2);

            lblStatus = new Label();
            lblStatus.Text = "Sẵn sàng. Chọn các hạng mục cần tăng tốc rồi bấm [Áp dụng Tối ưu] hoặc chuyển sang Tab [Quản lý Startup].";
            lblStatus.Font = new Font("Segoe UI", 8.8f);
            lblStatus.ForeColor = Color.FromArgb(71, 85, 105);
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;

            bottomTbl.Controls.Add(progressBar, 0, 0);
            bottomTbl.Controls.Add(lblStatus, 0, 1);
            bottom.Controls.Add(bottomTbl);
            bottom.Controls.Add(topBorder);

            // Center TabControl
            Panel center = new Panel();
            center.Dock = DockStyle.Fill;
            center.Padding = new Padding(18, 4, 18, 10);

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Font = new Font("Segoe UI", 9.8f, FontStyle.Bold);

            TabPage tabBoost = new TabPage("⚡ 1. Tối Ưu Hóa Tốc Độ (5 Hạng Mục)");
            tabBoost.BackColor = Color.White;
            tabBoost.Padding = new Padding(18, 14, 18, 14);
            tabBoost.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            TableLayoutPanel boostLayout = new TableLayoutPanel();
            boostLayout.Dock = DockStyle.Fill;
            boostLayout.ColumnCount = 1;
            boostLayout.RowCount = 7;
            boostLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            boostLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            chkRam = CreateOptionCheck("Giải phóng RAM rảnh & xả bộ nhớ đệm Standby bị nghẽn (giúp máy hết đơ ngay, không làm tắt ứng dụng)");
            chkPower = CreateOptionCheck("Kích hoạt chế độ nguồn Hiệu năng cao (High / Ultimate Performance — giữ xung nhịp CPU ổn định)");
            chkVisual = CreateOptionCheck("Tăng tốc phản hồi Giao diện: Tắt hiệu ứng mờ nặng GPU, hạ trễ Menu xuống 20ms (vẫn giữ Font chữ nét & ảnh xem trước)");
            chkBackground = CreateOptionCheck("Tắt App UWP chạy nền, Widgets WebView2 ngốn RAM, Xbox GameDVR, Quảng cáo Start Menu & Telemetry nền");
            chkSsdTrim = CreateOptionCheck("Tối ưu TRIM ổ cứng SSD vật lý cục bộ (defrag /L), tăng ưu tiên CPU ứng dụng trước mặt & làm sạch DNS cache");

            TableLayoutPanel boostBtnRow = new TableLayoutPanel();
            boostBtnRow.Dock = DockStyle.Fill;
            boostBtnRow.Margin = new Padding(0, 8, 0, 0);
            boostBtnRow.ColumnCount = 2;
            boostBtnRow.RowCount = 1;
            boostBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
            boostBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            boostBtnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnApply = new Button();
            btnApply.UseMnemonic = false;
            btnApply.Text = "⚡  ÁP DỤNG CÁC MỤC TỐI ƯU ĐÃ CHỌN";
            btnApply.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            btnApply.Dock = DockStyle.Fill;
            btnApply.Margin = new Padding(0, 0, 8, 0);
            btnApply.FlatStyle = FlatStyle.Flat;
            btnApply.BackColor = Color.FromArgb(2, 132, 199);
            btnApply.ForeColor = Color.White;
            btnApply.FlatAppearance.BorderSize = 0;
            btnApply.Cursor = Cursors.Hand;
            btnApply.Click += OnApplyClicked;

            btnRestore = new Button();
            btnRestore.UseMnemonic = false;
            btnRestore.Text = "↻  Khôi phục Mặc định Windows";
            btnRestore.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnRestore.Dock = DockStyle.Fill;
            btnRestore.Margin = new Padding(6, 0, 0, 0);
            btnRestore.FlatStyle = FlatStyle.Flat;
            btnRestore.BackColor = Color.FromArgb(254, 243, 199);
            btnRestore.ForeColor = Color.FromArgb(146, 64, 14);
            btnRestore.FlatAppearance.BorderColor = Color.FromArgb(251, 191, 36);
            btnRestore.Cursor = Cursors.Hand;
            btnRestore.Click += OnRestoreClicked;

            boostBtnRow.Controls.Add(btnApply, 0, 0);
            boostBtnRow.Controls.Add(btnRestore, 1, 0);

            boostLayout.Controls.Add(chkRam, 0, 0);
            boostLayout.Controls.Add(chkPower, 0, 1);
            boostLayout.Controls.Add(chkVisual, 0, 2);
            boostLayout.Controls.Add(chkBackground, 0, 3);
            boostLayout.Controls.Add(chkSsdTrim, 0, 4);
            boostLayout.Controls.Add(boostBtnRow, 0, 5);
            tabBoost.Controls.Add(boostLayout);

            // Tab 2: Startup Manager
            TabPage tabStartup = new TabPage("▶ 2. Quản Lý Ứng Dụng Khởi Động Cùng Windows (Startup)");
            tabStartup.BackColor = Color.White;
            tabStartup.Padding = new Padding(14);
            tabStartup.Font = new Font("Segoe UI", 9.2f, FontStyle.Regular);

            Panel startupBottom = new Panel();
            startupBottom.Dock = DockStyle.Bottom;
            startupBottom.Height = 48;

            btnToggleStartup = new Button();
            btnToggleStartup.UseMnemonic = false;
            btnToggleStartup.Text = "▶  Bật / Tắt mục khởi động đang chọn";
            btnToggleStartup.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnToggleStartup.Size = new Size(280, 38);
            btnToggleStartup.Location = new Point(0, 8);
            btnToggleStartup.FlatStyle = FlatStyle.Flat;
            btnToggleStartup.BackColor = Color.FromArgb(16, 185, 129);
            btnToggleStartup.ForeColor = Color.White;
            btnToggleStartup.FlatAppearance.BorderSize = 0;
            btnToggleStartup.Cursor = Cursors.Hand;
            btnToggleStartup.Click += OnToggleStartupClicked;

            Button btnRefreshStartup = new Button();
            btnRefreshStartup.UseMnemonic = false;
            btnRefreshStartup.Text = "↻  Làm mới danh sách";
            btnRefreshStartup.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnRefreshStartup.Size = new Size(165, 38);
            btnRefreshStartup.Location = new Point(292, 8);
            btnRefreshStartup.FlatStyle = FlatStyle.Flat;
            btnRefreshStartup.BackColor = Color.FromArgb(241, 245, 249);
            btnRefreshStartup.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnRefreshStartup.Click += delegate { RefreshStartupList(); };

            startupBottom.Controls.Add(btnToggleStartup);
            startupBottom.Controls.Add(btnRefreshStartup);

            lvStartup = new ListView();
            lvStartup.Dock = DockStyle.Fill;
            lvStartup.View = View.Details;
            lvStartup.FullRowSelect = true;
            lvStartup.GridLines = true;
            lvStartup.Columns.Add("Trạng thái", 105);
            lvStartup.Columns.Add("Khuyến nghị", 125);
            lvStartup.Columns.Add("Tên ứng dụng", 190);
            lvStartup.Columns.Add("Phạm vi", 155);
            lvStartup.Columns.Add("Lệnh khởi chạy", 265);
            lvStartup.DoubleClick += OnToggleStartupClicked;

            tabStartup.Controls.Add(lvStartup);
            tabStartup.Controls.Add(startupBottom);

            tabs.TabPages.Add(tabBoost);
            tabs.TabPages.Add(tabStartup);
            center.Controls.Add(tabs);

            this.Controls.Add(center);
            this.Controls.Add(statsPanel);
            this.Controls.Add(header);
            this.Controls.Add(bottom);
            this.Controls.Add(footerBar);

            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private Panel CreateRamCard(string caption, out Label valLbl, out Button quickBtn)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.Margin = new Padding(5, 0, 5, 0);
            p.BackColor = Color.White;
            p.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.Padding = new Padding(8, 6, 8, 6);
            row.ColumnCount = 2;
            row.RowCount = 1;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92f));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            TableLayoutPanel leftCol = new TableLayoutPanel();
            leftCol.Dock = DockStyle.Fill;
            leftCol.Margin = new Padding(0);
            leftCol.ColumnCount = 1;
            leftCol.RowCount = 2;
            leftCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 42f));
            leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 58f));

            Label c = new Label();
            c.UseMnemonic = false;
            c.Text = caption;
            c.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            c.ForeColor = Color.FromArgb(100, 116, 139);
            c.Dock = DockStyle.Fill;
            c.TextAlign = ContentAlignment.MiddleCenter;

            valLbl = new Label();
            valLbl.Text = "...";
            valLbl.Font = new Font("Segoe UI", 11.2f, FontStyle.Bold);
            valLbl.ForeColor = Color.FromArgb(2, 132, 199);
            valLbl.Dock = DockStyle.Fill;
            valLbl.TextAlign = ContentAlignment.MiddleCenter;

            leftCol.Controls.Add(c, 0, 0);
            leftCol.Controls.Add(valLbl, 0, 1);

            quickBtn = new Button();
            quickBtn.Text = "⚡ Xả RAM";
            quickBtn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            quickBtn.Size = new Size(84, 34);
            quickBtn.Anchor = AnchorStyles.None;
            quickBtn.FlatStyle = FlatStyle.Flat;
            quickBtn.BackColor = Color.FromArgb(224, 242, 254);
            quickBtn.ForeColor = Color.FromArgb(3, 105, 161);
            quickBtn.FlatAppearance.BorderColor = Color.FromArgb(125, 211, 252);
            quickBtn.Cursor = Cursors.Hand;
            quickBtn.Click += OnQuickRamClicked;

            row.Controls.Add(leftCol, 0, 0);
            row.Controls.Add(quickBtn, 1, 0);
            p.Controls.Add(row);
            return p;
        }

        private Panel CreateCard(string caption, out Label valLbl, Color valColor)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.Margin = new Padding(5, 0, 5, 0);
            p.BackColor = Color.White;
            p.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Fill;
            inner.Padding = new Padding(6, 6, 6, 6);
            inner.ColumnCount = 1;
            inner.RowCount = 2;
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 42f));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 58f));

            Label c = new Label();
            c.UseMnemonic = false;
            c.Text = caption;
            c.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            c.ForeColor = Color.FromArgb(100, 116, 139);
            c.Dock = DockStyle.Fill;
            c.TextAlign = ContentAlignment.MiddleCenter;

            valLbl = new Label();
            valLbl.Text = "...";
            valLbl.Font = new Font("Segoe UI", 11.2f, FontStyle.Bold);
            valLbl.ForeColor = valColor;
            valLbl.Dock = DockStyle.Fill;
            valLbl.TextAlign = ContentAlignment.MiddleCenter;

            inner.Controls.Add(c, 0, 0);
            inner.Controls.Add(valLbl, 0, 1);
            p.Controls.Add(inner);
            return p;
        }

        private CheckBox CreateOptionCheck(string text)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = "  " + text;
            cb.Checked = true;
            cb.Font = new Font("Segoe UI", 9.6f, FontStyle.Bold);
            cb.ForeColor = Color.FromArgb(15, 23, 42);
            cb.Dock = DockStyle.Fill;
            cb.Cursor = Cursors.Hand;
            return cb;
        }

        private void RefreshLiveMetrics()
        {
            NativeMethods.MEMORYSTATUSEX mem = new NativeMethods.MEMORYSTATUSEX();
            if (NativeMethods.GlobalMemoryStatusEx(mem))
            {
                ulong used = mem.ullTotalPhys - mem.ullAvailPhys;
                lblRamStat.Text = string.Format("{0} / {1} ({2}%)", Program.FormatBytes((long)used), Program.FormatBytes((long)mem.ullTotalPhys), mem.dwMemoryLoad);
            }

            string plan = OptimizerCore.GetPowerPlanName();
            lblPowerStat.Text = plan;
            bool isPerf = plan.IndexOf("High", StringComparison.OrdinalIgnoreCase) >= 0 || plan.IndexOf("Ultimate", StringComparison.OrdinalIgnoreCase) >= 0;
            lblPowerStat.ForeColor = isPerf ? Color.FromArgb(5, 150, 105) : Color.FromArgb(217, 119, 6);

            bool transp = OptimizerCore.ReadUserDword(Targets, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) != 0;
            bool bgOff = OptimizerCore.ReadUserDword(Targets, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0) == 1;

            if (!transp && bgOff)
            {
                lblUiStat.Text = "✓ Đã tối ưu mượt nhẹ";
                lblUiStat.ForeColor = Color.FromArgb(5, 150, 105);
            }
            else
            {
                lblUiStat.Text = (transp ? "Mờ kính: BẬT" : "Mờ kính: TẮT") + " • " + (bgOff ? "Nền: TẮT" : "Nền: BẬT");
                lblUiStat.ForeColor = Color.FromArgb(217, 119, 6);
            }
        }

        private void RefreshStartupList()
        {
            List<StartupEntry> list = OptimizerCore.CollectStartupEntries(Targets);
            lvStartup.BeginUpdate();
            lvStartup.Items.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                StartupEntry e = list[i];
                ListViewItem lvi = new ListViewItem(e.IsEnabled ? "● Đang BẬT" : "○ Đã TẮT");
                lvi.SubItems.Add(e.IsProtected ? "★ Nên giữ lại" : "Có thể tắt");
                lvi.SubItems.Add(e.Name);
                lvi.SubItems.Add(e.ScopeLabel);
                lvi.SubItems.Add(e.Command);
                lvi.Tag = e;
                if (!e.IsEnabled) lvi.ForeColor = Color.Gray;
                else if (e.IsProtected) lvi.ForeColor = Color.FromArgb(3, 105, 161);
                lvStartup.Items.Add(lvi);
            }
            lvStartup.EndUpdate();
        }

        private void OnQuickRamClicked(object sender, EventArgs e)
        {
            if (isBusy) return;
            btnQuickRam.Enabled = false;
            int procs;
            long freed = OptimizerCore.BoostRamNow(out procs);
            RefreshLiveMetrics();
            btnQuickRam.Enabled = true;
            lblStatus.Text = string.Format("Đã thu hồi bộ nhớ RAM rảnh từ {0} tiến trình (Giải phóng ngay +{1}).", procs, Program.FormatBytes(freed));
        }

        private void OnApplyClicked(object sender, EventArgs e)
        {
            if (isBusy) return;
            if (!chkRam.Checked && !chkPower.Checked && !chkVisual.Checked && !chkBackground.Checked && !chkSsdTrim.Checked)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 hạng mục tối ưu!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(this,
                "Xác nhận áp dụng các hạng mục tối ưu & tăng tốc đã tích chọn cho máy trạm này?\n\n(Tool sẽ tự lưu bản sao lưu cấu hình gốc để bạn có thể hoàn tác bất cứ lúc nào)",
                "Xác nhận Tối ưu Tăng tốc [Yes / No]", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            isBusy = true;
            btnApply.Enabled = false;
            btnRestore.Enabled = false;
            progressBar.Value = 10;

            bool doRam = chkRam.Checked, doPwr = chkPower.Checked, doVis = chkVisual.Checked, doBg = chkBackground.Checked, doSsd = chkSsdTrim.Checked;

            Thread t = new Thread(delegate()
            {
                long freedRam = 0;
                int trimmed = 0;
                OptimizerCore.SaveBackupIfMissing(Targets);

                if (doRam) { SetProg(25, "Đang giải phóng RAM & xả bộ nhớ đệm Standby..."); freedRam = OptimizerCore.BoostRamNow(out trimmed); }
                if (doPwr) { SetProg(45, "Đang kích hoạt chế độ nguồn Hiệu năng cao..."); OptimizerCore.ApplyPowerPlan(); }
                if (doVis) { SetProg(65, "Đang tối ưu độ nhạy Giao diện & tắt hiệu ứng mờ nặng..."); OptimizerCore.ApplyVisualSpeed(Targets); }
                if (doBg)  { SetProg(82, "Đang tắt UWP chạy nền, Widgets, GameDVR & Telemetry..."); OptimizerCore.ApplyBackgroundAndTelemetry(Targets); }
                if (doSsd) { SetProg(94, "Đang chạy SSD TRIM trên ổ cứng cục bộ & làm sạch DNS..."); OptimizerCore.ApplySsdTrimAndCpuPriority(); }

                SafeUi(delegate
                {
                    progressBar.Value = 100;
                    RefreshLiveMetrics();
                    isBusy = false;
                    btnApply.Enabled = true;
                    btnRestore.Enabled = true;
                    lblStatus.Text = "Hoàn tất tối ưu hóa & tăng tốc máy trạm!";
                    MessageBox.Show(this,
                        string.Format("ĐÃ HOÀN TẤT TỐI ƯU TĂNG TỐC MÁY TRẠM!\n\n✓ RAM vừa thu hồi thêm: +{0} ({1} tiến trình)\n✓ Chế độ nguồn: {2}\n✓ Đã áp dụng phản hồi giao diện tức thì!",
                            Program.FormatBytes(freedRam), trimmed, OptimizerCore.GetPowerPlanName()),
                        "Tối ưu hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void OnRestoreClicked(object sender, EventArgs e)
        {
            if (isBusy) return;
            if (MessageBox.Show(this,
                "Bạn có chắc chắn muốn KHÔI PHỤC lại toàn bộ hiệu ứng hình ảnh, chế độ nguồn và dịch vụ nền về mặc định của Windows không?",
                "Xác nhận Khôi phục mặc định [Yes / No]", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            OptimizerCore.RestoreDefaults(Targets);
            RefreshLiveMetrics();
            lblStatus.Text = "Đã khôi phục toàn bộ thiết lập về mặc định của Windows.";
            MessageBox.Show(this, "Đã khôi phục thiết lập mặc định thành công!", "Hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnToggleStartupClicked(object sender, EventArgs e)
        {
            if (lvStartup.SelectedItems.Count == 0)
            {
                MessageBox.Show(this, "Hãy bấm chọn 1 ứng dụng trong bảng trước!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            StartupEntry entry = lvStartup.SelectedItems[0].Tag as StartupEntry;
            if (entry == null) return;

            string warn = (entry.IsEnabled && entry.IsProtected)
                ? "\n\n⚠️ LƯU Ý: Đây là thành phần Bảo mật / VPN / Bộ gõ / Driver âm thanh được khuyến nghị NÊN GIỮ LẠI."
                : "";

            string verb = entry.IsEnabled ? "TẠM TẮT khởi động cùng Windows" : "BẬT LẠI khởi động cùng Windows";
            if (MessageBox.Show(this, "Xác nhận " + verb + " cho ứng dụng:\n• " + entry.Name + warn,
                "Xác nhận thay đổi Startup [Yes / No]", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                if (OptimizerCore.ToggleStartup(entry))
                {
                    RefreshStartupList();
                    lblStatus.Text = "Đã cập nhật trạng thái khởi động của: " + entry.Name;
                }
            }
        }

        private void SetProg(int pct, string msg)
        {
            SafeUi(delegate { progressBar.Value = pct; lblStatus.Text = msg; });
        }

        private void SafeUi(MethodInvoker action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try { if (this.InvokeRequired) this.BeginInvoke(action); else action(); } catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool allowTest = HasArg(args, "--allow-non-admin-test");
            bool headlessTest = HasArg(args, "--headless-test");

            string adminAcc;
            bool isAdmin = CheckAdmin(out adminAcc);
            if (!isAdmin && !allowTest)
            {
                if (!TryRelaunchAdmin(args))
                {
                    MessageBox.Show("Công cụ yêu cầu chạy bằng quyền Administrator / Domain Admin!",
                        "WinSpeedOptimizer - Yêu cầu quyền Admin", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                return 0;
            }

            List<ActiveUserTarget> targets = OptimizerCore.ResolveTargetUserHives();
            if (headlessTest)
            {
                using (SpeedForm f = new SpeedForm(adminAcc, targets))
                {
                    ForceHandles(f);
                    f.PerformLayout();
                    Rectangle qRect = GetBoundsInForm(f, f.DebugQuickRamButton);
                    Rectangle aRect = GetBoundsInForm(f, f.DebugApplyButton);
                    Rectangle rRect = GetBoundsInForm(f, f.DebugRestoreButton);
                    bool qOk = qRect.Left >= 0 && qRect.Right <= f.ClientSize.Width && qRect.Width >= 70;
                    bool aOk = aRect.Left >= 0 && aRect.Right <= f.ClientSize.Width && aRect.Width >= 250;
                    bool rOk = rRect.Left >= 0 && rRect.Right <= f.ClientSize.Width && rRect.Width >= 180;
                    bool footOk = f.DebugFooterBar.Bottom == f.ClientSize.Height && f.DebugFooterLabel.Text.Contains("2027 Nguyễn Duy Khánh");
                    Console.WriteLine(string.Format("WinSpeedOptimizer GUI v3.1 OK | Form={0}x{1} | QuickRam=({2},{3},{4}x{5}) | Apply=({6},{7},{8}x{9}) | Restore=({10},{11},{12}x{13}) | FooterY={14}..{15}",
                        f.ClientSize.Width, f.ClientSize.Height,
                        qRect.X, qRect.Y, qRect.Width, qRect.Height,
                        aRect.X, aRect.Y, aRect.Width, aRect.Height,
                        rRect.X, rRect.Y, rRect.Width, rRect.Height,
                        f.DebugFooterBar.Top, f.DebugFooterBar.Bottom));
                    if (!qOk || !aOk || !rOk || !footOk) return 2;
                }
                return 0;
            }

            Application.Run(new SpeedForm(adminAcc, targets));
            return 0;
        }

        private static void ForceHandles(Control c)
        {
            IntPtr h = c.Handle;
            for (int i = 0; i < c.Controls.Count; i++) ForceHandles(c.Controls[i]);
        }

        private static Rectangle GetBoundsInForm(Form root, Control c)
        {
            int x = 0, y = 0;
            for (Control cur = c; cur != null && cur != root; cur = cur.Parent) { x += cur.Left; y += cur.Top; }
            return new Rectangle(x, y, c.Width, c.Height);
        }

        private static bool CheckAdmin(out string name)
        {
            name = "Unknown";
            try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) { name = id.Name; return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }
            catch { return false; }
        }

        private static bool TryRelaunchAdmin(string[] args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, args != null ? string.Join(" ", args) : "");
                psi.UseShellExecute = true; psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        private static bool HasArg(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] u = new string[] { "B", "KB", "MB", "GB", "TB" };
            double v = bytes; int idx = 0;
            while (v >= 1024.0 && idx < u.Length - 1) { v /= 1024.0; idx++; }
            return idx == 0 ? string.Format("{0} B", bytes) : string.Format("{0:0.00} {1}", v, u[idx]);
        }
    }
}
