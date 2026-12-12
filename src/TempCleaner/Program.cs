using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TempCleaner
{
    internal sealed class TempFolderItem
    {
        public string Path;
        public long SizeBytes;
        public int NestedFileCount;
        public int NestedDirCount;
        public bool KeepRootContainer;
    }

    internal sealed class TempFileItem
    {
        public string Path;
        public long SizeBytes;
    }

    internal struct DeleteStats
    {
        public long DeletedFiles;
        public long DeletedFolders;
        public long FreedBytes;
        public long SkippedLocked;
    }

    internal static class NativeMethods
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        public const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
        public const uint DRIVE_FIXED = 3;
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        public enum FINDEX_INFO_LEVELS { FindExInfoStandard = 0, FindExInfoBasic = 1 }
        public enum FINDEX_SEARCH_OPS { FindExSearchNameMatch = 0 }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public FILETIME ftCreationTime;
            public FILETIME ftLastAccessTime;
            public FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileExW(string lpFileName, FINDEX_INFO_LEVELS fInfoLevelId, out WIN32_FIND_DATAW lpFindFileData, FINDEX_SEARCH_OPS fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindClose(IntPtr hFindFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteFileW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetFileAttributesW(string lpFileName, uint dwFileAttributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetFileAttributesW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetDriveTypeW(string lpRootPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint QueryDosDeviceW(string lpDeviceName, StringBuilder lpTargetPath, int ucchMax);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();
    }

    internal static class LocalDiskGuard
    {
        public static bool IsStrictlyLocalFixedDrive(string driveRoot)
        {
            if (string.IsNullOrEmpty(driveRoot)) return false;
            string root = driveRoot.Replace('/', '\\');
            if (!root.EndsWith("\\", StringComparison.Ordinal)) root += "\\";
            if (root.Length != 3 || !char.IsLetter(root[0]) || root[1] != ':' || root[2] != '\\') return false;

            try
            {
                DriveInfo di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed || !di.IsReady) return false;
            }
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
                nt.IndexOf("Redirector", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            uint attrs = NativeMethods.GetFileAttributesW(@"\\?\" + root);
            if (attrs == NativeMethods.INVALID_FILE_ATTRIBUTES || (attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return false;

            return true;
        }

        public static List<string> GetStrictlyLocalFixedDrives(out List<string> blockedNetworkDrives)
        {
            List<string> valid = new List<string>();
            blockedNetworkDrives = new List<string>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                string r = d.RootDirectory.FullName;
                if (d.DriveType == DriveType.Network)
                {
                    blockedNetworkDrives.Add(r.TrimEnd('\\'));
                    continue;
                }
                if (IsStrictlyLocalFixedDrive(r)) valid.Add(r);
            }
            return valid;
        }
    }

    internal sealed class ScannerCore
    {
        private readonly HashSet<string> ProtectedCoreDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> ProtectedRootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> KeepContainerDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> SpecialTempDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly string SelfExePath;

        private readonly object QueueLock = new object();
        private readonly Queue<string> WorkQueue = new Queue<string>();
        private int ActiveWorkers = 0;

        private readonly object ResultsLock = new object();
        public readonly List<TempFolderItem> FoundFolders = new List<TempFolderItem>();
        public readonly List<TempFileItem> FoundFiles = new List<TempFileItem>();

        public long ScannedDirsCount = 0;
        public long ScannedFilesCount = 0;
        public long TotalMatchedBytes = 0;

        public ScannerCore(string selfExe)
        {
            SelfExePath = NormalizePath(selfExe);
        }

        public void InitializeRules(List<string> roots)
        {
            ProtectedCoreDirs.Clear();
            ProtectedRootFiles.Clear();
            KeepContainerDirs.Clear();
            SpecialTempDirs.Clear();

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(winDir))
            {
                string[] subs = new string[]
                {
                    "WinSxS", "System32", "SysWOW64", "SysArm64", "servicing", "Boot",
                    "Installer", "Microsoft.NET", "SystemApps", "SystemResources",
                    "assembly", "Fonts", "INF", "PolicyDefinitions", "rescache", "schemas", "security", "CSC"
                };
                foreach (string s in subs) ProtectedCoreDirs.Add(NormalizePath(Path.Combine(winDir, s)));

                string wt = NormalizePath(Path.Combine(winDir, "Temp"));
                string st = NormalizePath(Path.Combine(winDir, "SystemTemp"));
                string pf = NormalizePath(Path.Combine(winDir, "Prefetch"));
                KeepContainerDirs.Add(wt); KeepContainerDirs.Add(st); KeepContainerDirs.Add(pf);
                SpecialTempDirs.Add(wt); SpecialTempDirs.Add(st); SpecialTempDirs.Add(pf);

                string sd = Path.GetPathRoot(winDir);
                if (!string.IsNullOrEmpty(sd))
                {
                    ProtectedCoreDirs.Add(NormalizePath(Path.Combine(sd, "Boot")));
                    ProtectedCoreDirs.Add(NormalizePath(Path.Combine(sd, "EFI")));
                    ProtectedCoreDirs.Add(NormalizePath(Path.Combine(sd, "Recovery")));
                }
            }

            // Also protect RoyalIT launcher cache folder so running tools aren't deleted mid-use
            string pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (!string.IsNullOrEmpty(pub)) ProtectedCoreDirs.Add(NormalizePath(Path.Combine(pub, "RoyalIT")));

            foreach (string r in roots)
            {
                string dr = Path.GetPathRoot(r);
                if (string.IsNullOrEmpty(dr)) continue;
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "System Volume Information")));
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "$Recycle.Bin")));
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "$Extend")));
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "$WinREAgent")));
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "Recovery")));
                ProtectedCoreDirs.Add(NormalizePath(Path.Combine(dr, "Config.Msi")));

                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "DumpStack.log.tmp")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "DumpStack.log")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "pagefile.sys")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "hiberfil.sys")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "swapfile.sys")));
            }

            AddSafeEnvTemp(Path.GetTempPath());
            AddSafeEnvTemp(Environment.GetEnvironmentVariable("TEMP"));
            AddSafeEnvTemp(Environment.GetEnvironmentVariable("TMP"));
        }

        private void AddSafeEnvTemp(string p)
        {
            if (string.IsNullOrEmpty(p)) return;
            try
            {
                string full = NormalizePath(Path.GetFullPath(p));
                if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(full)) &&
                    full.Length > 3 && !ProtectedCoreDirs.Contains(full))
                {
                    KeepContainerDirs.Add(full);
                    SpecialTempDirs.Add(full);
                }
            }
            catch { }
        }

        public void RunScan(List<string> roots, Action<long, int, int, long> onProgress)
        {
            FoundFolders.Clear();
            FoundFiles.Clear();
            ScannedDirsCount = 0;
            ScannedFilesCount = 0;
            TotalMatchedBytes = 0;
            ActiveWorkers = 0;

            lock (QueueLock)
            {
                WorkQueue.Clear();
                foreach (string r in roots)
                {
                    if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(r)))
                    {
                        WorkQueue.Enqueue(NormalizePath(r));
                    }
                }
            }

            int wc = Math.Min(Math.Max(Environment.ProcessorCount * 2, 4), 16);
            Thread[] workers = new Thread[wc];
            ManualResetEvent done = new ManualResetEvent(false);

            for (int i = 0; i < wc; i++)
            {
                workers[i] = new Thread(WorkerLoop);
                workers[i].IsBackground = true;
                workers[i].Start();
            }

            Thread prog = new Thread(delegate()
            {
                while (!done.WaitOne(160))
                {
                    int fc, flc;
                    lock (ResultsLock) { fc = FoundFolders.Count; flc = FoundFiles.Count; }
                    if (onProgress != null) onProgress(Interlocked.Read(ref ScannedDirsCount), fc, flc, Interlocked.Read(ref TotalMatchedBytes));
                }
            });
            prog.IsBackground = true;
            prog.Start();

            for (int i = 0; i < wc; i++) workers[i].Join();
            done.Set();
            prog.Join();

            FoundFolders.Sort(delegate(TempFolderItem a, TempFolderItem b) { return b.SizeBytes.CompareTo(a.SizeBytes); });
            FoundFiles.Sort(delegate(TempFileItem a, TempFileItem b) { return b.SizeBytes.CompareTo(a.SizeBytes); });
        }

        private void WorkerLoop()
        {
            while (true)
            {
                string dir = null;
                lock (QueueLock)
                {
                    while (WorkQueue.Count == 0 && ActiveWorkers > 0) Monitor.Wait(QueueLock);
                    if (WorkQueue.Count == 0 && ActiveWorkers == 0) break;
                    dir = WorkQueue.Dequeue();
                    ActiveWorkers++;
                }
                try { ScanDir(dir); }
                catch { }
                finally
                {
                    lock (QueueLock)
                    {
                        ActiveWorkers--;
                        if (WorkQueue.Count == 0 && ActiveWorkers == 0) Monitor.PulseAll(QueueLock);
                    }
                }
            }
        }

        private void ScanDir(string dirPath)
        {
            Interlocked.Increment(ref ScannedDirsCount);
            NativeMethods.WIN32_FIND_DATAW data;
            IntPtr h = NativeMethods.FindFirstFileExW(MakeSearchSpec(dirPath), NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic, out data, NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeMethods.FIND_FIRST_EX_LARGE_FETCH);
            if (h == NativeMethods.INVALID_HANDLE_VALUE) return;

            List<string> subDirs = null;
            List<TempFileItem> files = null;
            try
            {
                do
                {
                    string name = data.cFileName;
                    if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;
                    uint attrs = data.dwFileAttributes;
                    if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;

                    string child = CombineNorm(dirPath, name);
                    if ((attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        if (ProtectedCoreDirs.Contains(child)) continue;
                        if (IsTempFolder(name, child)) MeasureTempFolder(child);
                        else
                        {
                            if (subDirs == null) subDirs = new List<string>();
                            subDirs.Add(child);
                        }
                    }
                    else
                    {
                        Interlocked.Increment(ref ScannedFilesCount);
                        if (ProtectedRootFiles.Contains(child)) continue;
                        if (!string.IsNullOrEmpty(SelfExePath) && string.Equals(child, SelfExePath, StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsTempFile(name))
                        {
                            long sz = GetSize(data);
                            TempFileItem fi = new TempFileItem();
                            fi.Path = child;
                            fi.SizeBytes = sz;
                            if (files == null) files = new List<TempFileItem>();
                            files.Add(fi);
                            Interlocked.Add(ref TotalMatchedBytes, sz);
                        }
                    }
                }
                while (NativeMethods.FindNextFileW(h, out data));
            }
            finally { NativeMethods.FindClose(h); }

            if (files != null) { lock (ResultsLock) { FoundFiles.AddRange(files); } }
            if (subDirs != null)
            {
                lock (QueueLock)
                {
                    for (int i = 0; i < subDirs.Count; i++) WorkQueue.Enqueue(subDirs[i]);
                    Monitor.PulseAll(QueueLock);
                }
            }
        }

        private void MeasureTempFolder(string root)
        {
            long bytes = 0;
            int fc = 0, dc = 0;
            bool hasSelf = false;
            Stack<string> st = new Stack<string>();
            st.Push(root);

            while (st.Count > 0)
            {
                string cur = st.Pop();
                Interlocked.Increment(ref ScannedDirsCount);
                NativeMethods.WIN32_FIND_DATAW data;
                IntPtr h = NativeMethods.FindFirstFileExW(MakeSearchSpec(cur), NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic, out data, NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeMethods.FIND_FIRST_EX_LARGE_FETCH);
                if (h == NativeMethods.INVALID_HANDLE_VALUE) continue;
                try
                {
                    do
                    {
                        string name = data.cFileName;
                        if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;
                        uint attrs = data.dwFileAttributes;
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                        string child = CombineNorm(cur, name);
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (!ProtectedCoreDirs.Contains(child)) { dc++; st.Push(child); }
                        }
                        else
                        {
                            Interlocked.Increment(ref ScannedFilesCount);
                            if (!string.IsNullOrEmpty(SelfExePath) && string.Equals(child, SelfExePath, StringComparison.OrdinalIgnoreCase)) { hasSelf = true; continue; }
                            fc++;
                            bytes += GetSize(data);
                        }
                    }
                    while (NativeMethods.FindNextFileW(h, out data));
                }
                finally { NativeMethods.FindClose(h); }
            }

            bool keep = hasSelf || ShouldKeepContainer(root);
            if (keep && fc == 0 && dc == 0) return;

            TempFolderItem item = new TempFolderItem();
            item.Path = root; item.SizeBytes = bytes; item.NestedFileCount = fc; item.NestedDirCount = dc; item.KeepRootContainer = keep;
            Interlocked.Add(ref TotalMatchedBytes, bytes);
            lock (ResultsLock) { FoundFolders.Add(item); }
        }

        public DeleteStats ExecuteCleanup(Action<int, DeleteStats> onProgress)
        {
            DeleteStats stats = new DeleteStats();
            int total = FoundFolders.Count + FoundFiles.Count;
            int done = 0;

            for (int i = 0; i < FoundFolders.Count; i++)
            {
                if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(FoundFolders[i].Path)))
                {
                    CleanFolder(FoundFolders[i].Path, FoundFolders[i].KeepRootContainer, ref stats);
                }
                done++;
                if (onProgress != null) onProgress(total > 0 ? (done * 100 / total) : 100, stats);
            }

            for (int i = 0; i < FoundFiles.Count; i++)
            {
                if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(FoundFiles[i].Path)))
                {
                    if (DeleteFileSafe(FoundFiles[i].Path)) { stats.DeletedFiles++; stats.FreedBytes += FoundFiles[i].SizeBytes; }
                    else stats.SkippedLocked++;
                }
                done++;
                if (onProgress != null && (i % 10 == 0 || i == FoundFiles.Count - 1)) onProgress(total > 0 ? (done * 100 / total) : 100, stats);
            }
            return stats;
        }

        private void CleanFolder(string rootPath, bool keepRoot, ref DeleteStats stats)
        {
            Stack<string> visit = new Stack<string>();
            Stack<string> delDirs = new Stack<string>();
            visit.Push(rootPath);

            while (visit.Count > 0)
            {
                string cur = visit.Pop();
                uint da = NativeMethods.GetFileAttributesW(MakeLong(cur));
                if (da == NativeMethods.INVALID_FILE_ATTRIBUTES || (da & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;

                if (!string.Equals(cur, rootPath, StringComparison.OrdinalIgnoreCase) || !keepRoot) delDirs.Push(cur);

                NativeMethods.WIN32_FIND_DATAW data;
                IntPtr h = NativeMethods.FindFirstFileExW(MakeSearchSpec(cur), NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic, out data, NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeMethods.FIND_FIRST_EX_LARGE_FETCH);
                if (h == NativeMethods.INVALID_HANDLE_VALUE) continue;
                try
                {
                    do
                    {
                        string name = data.cFileName;
                        if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;
                        uint attrs = data.dwFileAttributes;
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                        string child = CombineNorm(cur, name);
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (!ProtectedCoreDirs.Contains(child)) visit.Push(child);
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(SelfExePath) && string.Equals(child, SelfExePath, StringComparison.OrdinalIgnoreCase)) continue;
                            long sz = GetSize(data);
                            if (DeleteFileSafe(child)) { stats.DeletedFiles++; stats.FreedBytes += sz; }
                            else stats.SkippedLocked++;
                        }
                    }
                    while (NativeMethods.FindNextFileW(h, out data));
                }
                finally { NativeMethods.FindClose(h); }
            }

            while (delDirs.Count > 0)
            {
                if (DeleteDirSafe(delDirs.Pop())) stats.DeletedFolders++;
            }
        }

        private bool IsTempFolder(string name, string full)
        {
            if (SpecialTempDirs.Contains(full)) return true;
            if (string.Equals(name, "tmp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "temp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "_tmp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "~tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
            {
                uint pkg = NativeMethods.GetFileAttributesW(MakeLong(CombineNorm(full, "package.json")));
                if (pkg != NativeMethods.INVALID_FILE_ATTRIBUTES && (pkg & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) == 0) return false;
                return true;
            }
            return false;
        }

        private bool ShouldKeepContainer(string full)
        {
            if (KeepContainerDirs.Contains(full)) return true;
            if (full.EndsWith(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase)) return true;
            if (full.EndsWith(@"\AC\Temp", StringComparison.OrdinalIgnoreCase) && full.IndexOf(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string n = Path.GetFileName(full);
            if (!n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
            {
                if (full.IndexOf(@":\Program Files\", StringComparison.OrdinalIgnoreCase) == 1 ||
                    full.IndexOf(@":\Program Files (x86)\", StringComparison.OrdinalIgnoreCase) == 1 ||
                    full.IndexOf(@":\ProgramData\", StringComparison.OrdinalIgnoreCase) == 1) return true;
            }
            return false;
        }

        private static bool IsTempFile(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".temp", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith("._mp", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("~$", StringComparison.Ordinal);
        }

        private static bool DeleteFileSafe(string p)
        {
            string lp = MakeLong(p);
            uint a = NativeMethods.GetFileAttributesW(lp);
            if (a == NativeMethods.INVALID_FILE_ATTRIBUTES || (a & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return false;
            if (NativeMethods.DeleteFileW(lp)) return true;
            NativeMethods.SetFileAttributesW(lp, NativeMethods.FILE_ATTRIBUTE_NORMAL);
            return NativeMethods.DeleteFileW(lp);
        }

        private static bool DeleteDirSafe(string p)
        {
            string lp = MakeLong(p);
            uint a = NativeMethods.GetFileAttributesW(lp);
            if (a == NativeMethods.INVALID_FILE_ATTRIBUTES || (a & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0) return false;
            if (NativeMethods.RemoveDirectoryW(lp)) return true;
            NativeMethods.SetFileAttributesW(lp, NativeMethods.FILE_ATTRIBUTE_NORMAL);
            return NativeMethods.RemoveDirectoryW(lp);
        }

        public static string NormalizePath(string p)
        {
            if (string.IsNullOrEmpty(p)) return string.Empty;
            string s = p.Replace('/', '\\');
            if (s.Length > 3 && s.EndsWith("\\", StringComparison.Ordinal)) s = s.TrimEnd('\\');
            return s;
        }

        private static string CombineNorm(string d, string n) { return d.EndsWith("\\", StringComparison.Ordinal) ? d + n : d + "\\" + n; }
        private static string MakeLong(string p) { return p.StartsWith(@"\\?\", StringComparison.Ordinal) ? p : @"\\?\" + p; }
        private static string MakeSearchSpec(string d) { string lp = MakeLong(d); return lp.EndsWith("\\", StringComparison.Ordinal) ? lp + "*" : lp + "\\*"; }
        private static long GetSize(NativeMethods.WIN32_FIND_DATAW d) { return ((long)d.nFileSizeHigh << 32) | (long)d.nFileSizeLow; }
    }

    internal sealed class CleanerForm : Form
    {
        private readonly ScannerCore Engine;
        private readonly string AdminName;
        private Label lblDrivesVal;
        private Label lblCountVal;
        private Label lblSizeVal;
        private Label lblStatus;
        private ProgressBar progressBar;
        private ListView lvItems;
        private Button btnRescan;
        private Button btnClean;
        private Panel footerBar;
        private Label lblFooter;
        private bool isBusy = false;
        private long totalFoundBytes = 0;
        private long totalFoundFiles = 0;

        public CleanerForm(string adminName, string selfExe)
        {
            AdminName = adminName;
            Engine = new ScannerCore(selfExe);
            BuildUi();
        }

        public Button DebugCleanButton { get { return btnClean; } }
        public Button DebugRescanButton { get { return btnRescan; } }
        public Panel DebugFooterBar { get { return footerBar; } }
        public Label DebugFooterLabel { get { return lblFooter; } }

        private void BuildUi()
        {
            this.SuspendLayout();
            this.Text = "TempCleaner — Dọn Dẹp File & Thư Mục Tạm (Administrator)";
            this.Size = new Size(940, 670);
            this.MinimumSize = new Size(860, 590);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(244, 246, 250);
            this.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            // Top Banner
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = Color.FromArgb(15, 23, 42);
            header.Padding = new Padding(20, 10, 20, 8);

            Label lblTitle = new Label();
            lblTitle.UseMnemonic = false;
            lblTitle.Text = "DỌN DẸP FILE & THƯ MỤC TẠM TOÀN Ổ ĐĨA";
            lblTitle.Font = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 30;

            Label lblSub = new Label();
            lblSub.UseMnemonic = false;
            lblSub.Text = "Quyền Admin: " + AdminName + "   •   Khóa cứng an toàn: Chỉ quét ổ cứng vật lý trên máy (Chặn 100% File Server & Ổ mạng)";
            lblSub.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            lblSub.ForeColor = Color.FromArgb(52, 211, 153);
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
            footerAccent.BackColor = Color.FromArgb(16, 185, 129);

            lblFooter = new Label();
            lblFooter.UseMnemonic = false;
            lblFooter.Dock = DockStyle.Fill;
            lblFooter.TextAlign = ContentAlignment.MiddleCenter;
            lblFooter.Text = "© 2027 Nguyễn Duy Khánh. All rights reserved.";
            lblFooter.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            lblFooter.ForeColor = Color.FromArgb(226, 232, 240);
            footerBar.Controls.Add(lblFooter);
            footerBar.Controls.Add(footerAccent);

            // Bottom Action Bar (100% Dock + TableLayoutPanel so Clean Button never clips off-screen)
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 118;
            bottom.BackColor = Color.White;
            bottom.Padding = new Padding(18, 8, 18, 10);

            Panel topBorder = new Panel();
            topBorder.Dock = DockStyle.Top;
            topBorder.Height = 1;
            topBorder.BackColor = Color.FromArgb(226, 232, 240);

            TableLayoutPanel bottomLayout = new TableLayoutPanel();
            bottomLayout.Dock = DockStyle.Fill;
            bottomLayout.ColumnCount = 1;
            bottomLayout.RowCount = 3;
            bottomLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottomLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            bottomLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            bottomLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = new Padding(0, 2, 0, 2);

            lblStatus = new Label();
            lblStatus.Text = "Đang chuẩn bị quét ổ cứng cục bộ...";
            lblStatus.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            lblStatus.ForeColor = Color.FromArgb(71, 85, 105);
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;

            TableLayoutPanel btnRow = new TableLayoutPanel();
            btnRow.Dock = DockStyle.Fill;
            btnRow.ColumnCount = 2;
            btnRow.RowCount = 1;
            btnRow.Margin = new Padding(0, 2, 0, 0);
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68f));
            btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnRescan = new Button();
            btnRescan.UseMnemonic = false;
            btnRescan.Text = "↻  QUÉT LẠI FILE TẠM";
            btnRescan.Font = new Font("Segoe UI", 9.8f, FontStyle.Bold);
            btnRescan.Dock = DockStyle.Fill;
            btnRescan.Margin = new Padding(0, 2, 8, 0);
            btnRescan.FlatStyle = FlatStyle.Flat;
            btnRescan.BackColor = Color.FromArgb(241, 245, 249);
            btnRescan.ForeColor = Color.FromArgb(30, 41, 59);
            btnRescan.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnRescan.Cursor = Cursors.Hand;
            btnRescan.Click += delegate { StartScanAsync(); };

            btnClean = new Button();
            btnClean.UseMnemonic = false;
            btnClean.Text = "▶  DỌN DẸP & XÓA SẠCH FILE TẠM NGAY";
            btnClean.Font = new Font("Segoe UI", 10.8f, FontStyle.Bold);
            btnClean.Dock = DockStyle.Fill;
            btnClean.Margin = new Padding(6, 2, 0, 0);
            btnClean.FlatStyle = FlatStyle.Flat;
            btnClean.BackColor = Color.FromArgb(16, 185, 129);
            btnClean.ForeColor = Color.White;
            btnClean.FlatAppearance.BorderSize = 0;
            btnClean.Cursor = Cursors.Hand;
            btnClean.Click += OnCleanClicked;

            btnRow.Controls.Add(btnRescan, 0, 0);
            btnRow.Controls.Add(btnClean, 1, 0);

            bottomLayout.Controls.Add(progressBar, 0, 0);
            bottomLayout.Controls.Add(lblStatus, 0, 1);
            bottomLayout.Controls.Add(btnRow, 0, 2);

            bottom.Controls.Add(bottomLayout);
            bottom.Controls.Add(topBorder);

            // Top Stat Cards Panel
            Panel statsPanel = new Panel();
            statsPanel.Dock = DockStyle.Top;
            statsPanel.Height = 92;
            statsPanel.Padding = new Padding(18, 10, 18, 8);

            TableLayoutPanel cardsGrid = new TableLayoutPanel();
            cardsGrid.Dock = DockStyle.Fill;
            cardsGrid.ColumnCount = 3;
            cardsGrid.RowCount = 1;
            cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            cardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            cardsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            cardsGrid.Controls.Add(CreateStatCard("Ổ CỨNG VẬT LÝ QUÉT", "Đang kiểm tra...", Color.FromArgb(2, 132, 199), out lblDrivesVal), 0, 0);
            cardsGrid.Controls.Add(CreateStatCard("SỐ MỤC TẠM PHÁT HIỆN", "0 thư mục • 0 file", Color.FromArgb(30, 41, 59), out lblCountVal), 1, 0);
            cardsGrid.Controls.Add(CreateStatCard("DUNG LƯỢNG TẠM DỰ KIẾN XÓA", "0 B", Color.FromArgb(217, 119, 6), out lblSizeVal), 2, 0);
            statsPanel.Controls.Add(cardsGrid);

            // Main ListView Panel
            Panel centerPanel = new Panel();
            centerPanel.Dock = DockStyle.Fill;
            centerPanel.Padding = new Padding(18, 4, 18, 10);

            lvItems = new ListView();
            lvItems.Dock = DockStyle.Fill;
            lvItems.View = View.Details;
            lvItems.FullRowSelect = true;
            lvItems.GridLines = true;
            lvItems.Font = new Font("Segoe UI", 9f);
            lvItems.Columns.Add("Phân loại", 135);
            lvItems.Columns.Add("Dung lượng", 115, HorizontalAlignment.Right);
            lvItems.Columns.Add("Số file", 95, HorizontalAlignment.Right);
            lvItems.Columns.Add("Đường dẫn chi tiết trên máy", 520);

            centerPanel.Controls.Add(lvItems);

            // Z-order: Fill at index 0, inner Docks next, outer Docks last
            this.Controls.Add(centerPanel);
            this.Controls.Add(statsPanel);
            this.Controls.Add(header);
            this.Controls.Add(bottom);
            this.Controls.Add(footerBar);

            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ResumeLayout(false);
            this.PerformLayout();

            this.Shown += delegate { StartScanAsync(); };
        }

        private Panel CreateStatCard(string title, string initialValue, Color valueColor, out Label valueLabel)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(5, 0, 5, 0);
            card.BackColor = Color.White;
            card.BorderStyle = BorderStyle.FixedSingle;

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Fill;
            inner.Padding = new Padding(6, 6, 6, 6);
            inner.ColumnCount = 1;
            inner.RowCount = 2;
            inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 42f));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 58f));

            Label lblCap = new Label();
            lblCap.UseMnemonic = false;
            lblCap.Text = title;
            lblCap.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            lblCap.ForeColor = Color.FromArgb(100, 116, 139);
            lblCap.Dock = DockStyle.Fill;
            lblCap.TextAlign = ContentAlignment.MiddleCenter;

            valueLabel = new Label();
            valueLabel.UseMnemonic = false;
            valueLabel.Text = initialValue;
            valueLabel.Font = new Font("Segoe UI", 12.2f, FontStyle.Bold);
            valueLabel.ForeColor = valueColor;
            valueLabel.Dock = DockStyle.Fill;
            valueLabel.TextAlign = ContentAlignment.MiddleCenter;

            inner.Controls.Add(lblCap, 0, 0);
            inner.Controls.Add(valueLabel, 0, 1);
            card.Controls.Add(inner);
            return card;
        }

        private void StartScanAsync()
        {
            if (isBusy) return;
            isBusy = true;
            btnRescan.Enabled = false;
            btnClean.Enabled = false;
            btnClean.Text = "ĐANG QUÉT FILE TẠM... VUI LÒNG ĐỢI";
            btnClean.BackColor = Color.FromArgb(148, 163, 184);
            lvItems.Items.Clear();
            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.MarqueeAnimationSpeed = 25;

            List<string> blockedNets;
            List<string> roots = LocalDiskGuard.GetStrictlyLocalFixedDrives(out blockedNets);

            string driveLabel = string.Join(", ", roots.ToArray());
            if (blockedNets.Count > 0) driveLabel += " (Chặn ổ mạng: " + string.Join(",", blockedNets.ToArray()) + ")";
            lblDrivesVal.Text = string.IsNullOrEmpty(driveLabel) ? "Không tìm thấy" : driveLabel;

            Thread t = new Thread(delegate()
            {
                Stopwatch sw = Stopwatch.StartNew();
                Engine.InitializeRules(roots);
                Engine.RunScan(roots, delegate(long dirs, int fc, int flc, long bytes)
                {
                    SafeUi(delegate
                    {
                        lblStatus.Text = string.Format("Đang quét nhanh... Đã duyệt {0:N0} thư mục | Tìm thấy {1:N0} thư mục tạm, {2:N0} file tạm ({3})",
                            dirs, fc, flc, Program.FormatBytes(bytes));
                        lblCountVal.Text = string.Format("{0:N0} thư mục • {1:N0} file", fc, flc);
                        lblSizeVal.Text = Program.FormatBytes(bytes);
                    });
                });
                sw.Stop();

                SafeUi(delegate
                {
                    PopulateResults(sw.Elapsed.TotalSeconds);
                    progressBar.Style = ProgressBarStyle.Continuous;
                    progressBar.Value = 100;
                    isBusy = false;
                    btnRescan.Enabled = true;
                    bool hasItems = (Engine.FoundFolders.Count > 0 || Engine.FoundFiles.Count > 0);
                    btnClean.Enabled = true;
                    if (hasItems)
                    {
                        btnClean.BackColor = Color.FromArgb(16, 185, 129);
                        btnClean.Text = string.Format("▶  DỌN DẸP & XÓA SẠCH FILE TẠM NGAY ({0})", Program.FormatBytes(totalFoundBytes));
                    }
                    else
                    {
                        btnClean.BackColor = Color.FromArgb(100, 116, 139);
                        btnClean.Text = "✓  MÁY ĐÃ SẠCH — KHÔNG CÓ FILE TẠM CẦN XÓA";
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void PopulateResults(double elapsedSec)
        {
            lvItems.BeginUpdate();
            lvItems.Items.Clear();

            long nestedFiles = 0;
            long folderBytes = 0;
            for (int i = 0; i < Engine.FoundFolders.Count; i++)
            {
                TempFolderItem f = Engine.FoundFolders[i];
                nestedFiles += f.NestedFileCount;
                folderBytes += f.SizeBytes;

                if (i < 300)
                {
                    ListViewItem lvi = new ListViewItem("[Thư mục tạm]");
                    lvi.SubItems.Add(Program.FormatBytes(f.SizeBytes));
                    lvi.SubItems.Add(string.Format("{0:N0}", f.NestedFileCount));
                    lvi.SubItems.Add(f.Path + (f.KeepRootContainer ? "  [Dọn sạch bên trong]" : ""));
                    lvItems.Items.Add(lvi);
                }
            }

            long fileBytes = 0;
            for (int i = 0; i < Engine.FoundFiles.Count; i++)
            {
                TempFileItem fi = Engine.FoundFiles[i];
                fileBytes += fi.SizeBytes;

                if (i < 300)
                {
                    ListViewItem lvi = new ListViewItem("[File tạm rời]");
                    lvi.SubItems.Add(Program.FormatBytes(fi.SizeBytes));
                    lvi.SubItems.Add("1");
                    lvi.SubItems.Add(fi.Path);
                    lvItems.Items.Add(lvi);
                }
            }

            lvItems.EndUpdate();

            totalFoundBytes = folderBytes + fileBytes;
            totalFoundFiles = nestedFiles + Engine.FoundFiles.Count;

            lblCountVal.Text = string.Format("{0:N0} folder • {1:N0} file", Engine.FoundFolders.Count, totalFoundFiles);
            lblSizeVal.Text = Program.FormatBytes(totalFoundBytes);

            if (totalFoundFiles == 0 && Engine.FoundFolders.Count == 0)
            {
                lblStatus.Text = string.Format("Hoàn tất quét ({0:0.0}s) — Máy sạch sẽ, không phát hiện file tạm cần xóa!", elapsedSec);
            }
            else
            {
                lblStatus.Text = string.Format("Hoàn tất quét trong {0:0.0} giây (đã duyệt {1:N0} file). Bấm nút màu xanh bên dưới để xác nhận dọn dẹp.",
                    elapsedSec, Engine.ScannedFilesCount);
            }
        }

        private void OnCleanClicked(object sender, EventArgs e)
        {
            if (isBusy) return;
            if (Engine.FoundFolders.Count == 0 && Engine.FoundFiles.Count == 0)
            {
                MessageBox.Show(this, "Máy hiện tại đã sạch sẽ, không phát hiện file hoặc thư mục tạm nào cần xóa!",
                    "TempCleaner — Máy đã sạch", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string confirmMsg = string.Format(
                "Bạn có chắc chắn muốn DỌN DẸP & XÓA TOÀN BỘ các file/thư mục tạm đã phát hiện không?\n\n" +
                "• Thư mục tạm: {0:N0} thư mục\n" +
                "• Tổng số file tạm: {1:N0} file\n" +
                "• Dung lượng dự kiến giải phóng: {2}\n\n" +
                "(Cam kết an toàn: Không đụng tới File Server, ổ mạng, phiên đăng nhập trình duyệt và tin nhắn Zalo/Viber)",
                Engine.FoundFolders.Count, totalFoundFiles, Program.FormatBytes(totalFoundBytes));

            DialogResult dr = MessageBox.Show(this, confirmMsg, "Xác nhận dọn dẹp File Tạm [Yes / No]",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);

            if (dr != DialogResult.Yes)
            {
                lblStatus.Text = "Đã hủy thao tác xóa — Không có dữ liệu nào bị thay đổi.";
                return;
            }

            isBusy = true;
            btnRescan.Enabled = false;
            btnClean.Enabled = false;
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Value = 0;

            Thread t = new Thread(delegate()
            {
                Stopwatch sw = Stopwatch.StartNew();
                DeleteStats stats = Engine.ExecuteCleanup(delegate(int pct, DeleteStats st)
                {
                    SafeUi(delegate
                    {
                        progressBar.Value = Math.Min(Math.Max(pct, 0), 100);
                        lblStatus.Text = string.Format("Đang dọn dẹp ({0}%)... Đã xóa {1:N0} file, giải phóng {2}",
                            pct, st.DeletedFiles, Program.FormatBytes(st.FreedBytes));
                    });
                });
                sw.Stop();

                SafeUi(delegate
                {
                    progressBar.Value = 100;
                    isBusy = false;
                    btnRescan.Enabled = true;

                    string doneMsg = string.Format(
                        "DỌN DẸP HOÀN TẤT ({0:0.0} giây)!\n\n" +
                        "✓ File tạm đã xóa: {1:N0} file\n" +
                        "✓ Thư mục tạm đã xóa: {2:N0} thư mục\n" +
                        "✓ Dung lượng thực tế đã giải phóng: {3}\n" +
                        "• Mục đang bận (được bỏ qua an toàn): {4:N0} mục",
                        sw.Elapsed.TotalSeconds, stats.DeletedFiles, stats.DeletedFolders,
                        Program.FormatBytes(stats.FreedBytes), stats.SkippedLocked);

                    MessageBox.Show(this, doneMsg, "Kết quả dọn dẹp hoàn tất", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    StartScanAsync();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SafeUi(MethodInvoker action)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired) this.BeginInvoke(action);
                else action();
            }
            catch { }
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

            string accountName;
            bool isAdmin = CheckAdmin(out accountName);
            if (!isAdmin && !allowTest)
            {
                if (!TryRelaunchAdmin(args))
                {
                    MessageBox.Show("Công cụ yêu cầu chạy bằng quyền Administrator / Domain Admin!",
                        "TempCleaner - Yêu cầu quyền Admin", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                return 0;
            }

            string selfExe = string.Empty;
            try { selfExe = Process.GetCurrentProcess().MainModule.FileName; } catch { }

            if (headlessTest)
            {
                List<string> blocked;
                List<string> roots = LocalDiskGuard.GetStrictlyLocalFixedDrives(out blocked);
                using (CleanerForm f = new CleanerForm(accountName, selfExe))
                {
                    f.PerformLayout();
                    Rectangle cleanRect = GetBoundsInForm(f, f.DebugCleanButton);
                    Rectangle rescanRect = GetBoundsInForm(f, f.DebugRescanButton);
                    bool cleanVisible = cleanRect.Left >= 0 && cleanRect.Right <= f.ClientSize.Width && cleanRect.Top >= 0 && cleanRect.Bottom <= f.ClientSize.Height && cleanRect.Width >= 250;
                    bool rescanVisible = rescanRect.Left >= 0 && rescanRect.Right <= f.ClientSize.Width && rescanRect.Top >= 0 && rescanRect.Bottom <= f.ClientSize.Height && rescanRect.Width >= 150;
                    bool footerBottom = f.DebugFooterBar.Bottom == f.ClientSize.Height && f.DebugFooterLabel.Text.Contains("2027 Nguyễn Duy Khánh");
                    Console.WriteLine(string.Format("TempCleaner GUI v3.1 OK | Form={0}x{1} | Rescan=({2},{3},{4}x{5}) | Clean=({6},{7},{8}x{9}) | FooterY={10}..{11}",
                        f.ClientSize.Width, f.ClientSize.Height,
                        rescanRect.X, rescanRect.Y, rescanRect.Width, rescanRect.Height,
                        cleanRect.X, cleanRect.Y, cleanRect.Width, cleanRect.Height,
                        f.DebugFooterBar.Top, f.DebugFooterBar.Bottom));
                    if (!cleanVisible || !rescanVisible || !footerBottom) return 2;
                }
                return 0;
            }

            Application.Run(new CleanerForm(accountName, selfExe));
            return 0;
        }

        private static Rectangle GetBoundsInForm(Form root, Control c)
        {
            int x = 0, y = 0;
            for (Control cur = c; cur != null && cur != root; cur = cur.Parent)
            {
                x += cur.Left;
                y += cur.Top;
            }
            return new Rectangle(x, y, c.Width, c.Height);
        }

        private static bool CheckAdmin(out string name)
        {
            name = "Unknown";
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    name = id.Name;
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static bool TryRelaunchAdmin(string[] args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Process.GetCurrentProcess().MainModule.FileName;
                psi.Arguments = args != null ? string.Join(" ", args) : string.Empty;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        private static bool HasArg(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            string[] u = new string[] { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int idx = 0;
            while (v >= 1024.0 && idx < u.Length - 1) { v /= 1024.0; idx++; }
            return idx == 0 ? string.Format("{0} B", bytes) : string.Format("{0:0.00} {1}", v, u[idx]);
        }
    }
}
