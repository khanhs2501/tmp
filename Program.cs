using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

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

        public const uint FILE_ATTRIBUTE_READONLY = 0x00000001;
        public const uint FILE_ATTRIBUTE_HIDDEN = 0x00000002;
        public const uint FILE_ATTRIBUTE_SYSTEM = 0x00000004;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        public const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;

        public const uint DRIVE_FIXED = 3;
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        public enum FINDEX_INFO_LEVELS
        {
            FindExInfoStandard = 0,
            FindExInfoBasic = 1
        }

        public enum FINDEX_SEARCH_OPS
        {
            FindExSearchNameMatch = 0
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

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
        public static extern IntPtr FindFirstFileExW(
            string lpFileName,
            FINDEX_INFO_LEVELS fInfoLevelId,
            out WIN32_FIND_DATAW lpFindFileData,
            FINDEX_SEARCH_OPS fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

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

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetConsoleOutputCP(uint wCodePageID);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetConsoleCP(uint wCodePageID);
    }

    /// <summary>
    /// 5-layer Local-Disk-Only Firewall ensuring File Servers, NAS, SMB/UNC shares,
    /// Mapped Network Drives (Z:\), RDP Redirected Drives (tsclient), Offline Files (CSC),
    /// and Symlinks/DFS Links are NEVER touched — even when run by a Domain Admin!
    /// </summary>
    internal static class LocalDiskGuard
    {
        public static bool IsStrictlyLocalFixedDrive(string driveRoot, out string rejectReason)
        {
            rejectReason = string.Empty;
            if (string.IsNullOrEmpty(driveRoot))
            {
                rejectReason = "Đường dẫn ổ đĩa rỗng";
                return false;
            }

            string root = driveRoot.Replace('/', '\\');
            if (!root.EndsWith("\\", StringComparison.Ordinal))
            {
                root += "\\";
            }

            // Layer 1: Must strictly be an ASCII drive letter X:\ (hard-blocks \\Server\Share UNC, WebDAV, etc.)
            if (root.Length != 3 || !char.IsLetter(root[0]) || root[1] != ':' || root[2] != '\\')
            {
                rejectReason = "Không phải ký tự ổ cứng cục bộ (đã chặn đường dẫn mạng UNC / File Server)";
                return false;
            }

            // Layer 2: Both .NET DriveInfo & Win32 GetDriveTypeW must confirm DRIVE_FIXED
            try
            {
                DriveInfo di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed || !di.IsReady)
                {
                    rejectReason = string.Format("Loại ổ đĩa [{0}] không phải ổ cứng cố định trên máy", di.DriveType);
                    return false;
                }
            }
            catch (Exception ex)
            {
                rejectReason = ex.Message;
                return false;
            }

            if (NativeMethods.GetDriveTypeW(root) != NativeMethods.DRIVE_FIXED)
            {
                rejectReason = "Win32 GetDriveType không phải DRIVE_FIXED (đã chặn ổ mạng / USB)";
                return false;
            }

            // Layer 3: Kernel NT device path verification via QueryDosDeviceW
            // Blocks subst / DefineDosDevice mapped to SMB LanmanRedirector, WebDAV, DFS Mup, or Remote Desktop RdpDr (tsclient)
            string dosDevice = root.Substring(0, 2); // e.g. "C:"
            StringBuilder targetBuf = new StringBuilder(1024);
            uint chars = NativeMethods.QueryDosDeviceW(dosDevice, targetBuf, targetBuf.Capacity);
            if (chars == 0)
            {
                rejectReason = "Không xác thực được thiết bị phần cứng (QueryDosDevice)";
                return false;
            }

            string ntTarget = targetBuf.ToString();
            if (ntTarget.IndexOf("LanmanRedirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ntTarget.IndexOf("WebDavRedirector", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ntTarget.IndexOf(@"\Device\Mup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ntTarget.IndexOf(@"\Device\RdpDr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ntTarget.IndexOf(@"\UNC\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ntTarget.IndexOf("Redirector", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                rejectReason = string.Format("Ổ đĩa trỏ tới thiết bị mạng/RDP ({0}) - Đã chặn bảo vệ File Server", ntTarget);
                return false;
            }

            // Layer 4: Drive root itself must not be a ReparsePoint / Mounted network symlink
            uint rootAttrs = NativeMethods.GetFileAttributesW(@"\\?\" + root);
            if (rootAttrs == NativeMethods.INVALID_FILE_ATTRIBUTES ||
                (rootAttrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                rejectReason = "Gốc ổ đĩa là ReparsePoint/MountPoint không an toàn";
                return false;
            }

            return true;
        }

        public static bool ValidateCustomLocalPath(string rawPath, out string normalizedFullPath, out string rejectReason)
        {
            normalizedFullPath = string.Empty;
            rejectReason = string.Empty;

            if (string.IsNullOrEmpty(rawPath))
            {
                rejectReason = "Đường dẫn rỗng";
                return false;
            }

            string trimmed = rawPath.Trim();
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
                trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                rejectReason = "Chặn tuyệt đối đường dẫn mạng UNC / File Server (\\\\Server\\Share)";
                return false;
            }

            string full;
            try
            {
                full = Path.GetFullPath(trimmed);
            }
            catch (Exception ex)
            {
                rejectReason = ex.Message;
                return false;
            }

            string driveRoot = Path.GetPathRoot(full);
            if (!IsStrictlyLocalFixedDrive(driveRoot, out rejectReason))
            {
                return false;
            }

            if (!Directory.Exists(full))
            {
                rejectReason = "Thư mục không tồn tại";
                return false;
            }

            // Walk every parent directory down to drive root to block any path traversing a Symlink/Junction/DFS link
            string norm = Program.NormalizePath(full);
            string current = norm;
            while (!string.IsNullOrEmpty(current) && current.Length > 3)
            {
                uint attrs = NativeMethods.GetFileAttributesW(Program.MakeLongPath(current));
                if (attrs == NativeMethods.INVALID_FILE_ATTRIBUTES)
                {
                    rejectReason = "Không đọc được thuộc tính đường dẫn";
                    return false;
                }
                if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    rejectReason = string.Format("Đường dẫn đi qua Symlink/Junction ({0}) - Đã chặn bảo vệ File Server", current);
                    return false;
                }
                int parentIdx = current.LastIndexOf('\\');
                if (parentIdx <= 2) break;
                current = current.Substring(0, parentIdx);
            }

            normalizedFullPath = norm;
            return true;
        }

        public static List<string> GetStrictlyLocalFixedDrives(out List<string> blockedDrives)
        {
            List<string> validRoots = new List<string>();
            blockedDrives = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            DriveInfo[] allDrives = DriveInfo.GetDrives();
            foreach (DriveInfo d in allDrives)
            {
                string root = d.RootDirectory.FullName;
                if (d.DriveType == DriveType.Network)
                {
                    blockedDrives.Add(string.Format("{0} (Ổ mạng / File Server)", root));
                    continue;
                }

                string reason;
                if (IsStrictlyLocalFixedDrive(root, out reason))
                {
                    string norm = Program.NormalizePath(root);
                    if (seen.Add(norm))
                    {
                        validRoots.Add(root);
                    }
                }
                else if (d.DriveType != DriveType.CDRom && d.DriveType != DriveType.Removable)
                {
                    blockedDrives.Add(string.Format("{0} ({1})", root, reason));
                }
            }

            return validRoots;
        }
    }

    internal static class Program
    {
        private static readonly HashSet<string> ProtectedCoreDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ProtectedRootFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> KeepContainerDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> SpecialTempDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string SelfExePath = string.Empty;

        private static readonly object QueueLock = new object();
        private static readonly Queue<string> WorkQueue = new Queue<string>();
        private static int ActiveWorkers = 0;

        private static readonly object ResultsLock = new object();
        private static readonly List<TempFolderItem> FoundFolders = new List<TempFolderItem>();
        private static readonly List<TempFileItem> FoundFiles = new List<TempFileItem>();

        private static long ScannedDirsCount = 0;
        private static long ScannedFilesCount = 0;
        private static long TotalMatchedBytes = 0;

        private static int Main(string[] args)
        {
            SetupConsoleEncoding();

            bool scanOnly = false;
            bool autoYes = false;
            bool noPause = false;
            bool allowNonAdminTest = false;
            List<string> customPaths = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.Equals(arg, "--scan-only", StringComparison.OrdinalIgnoreCase))
                {
                    scanOnly = true;
                }
                else if (string.Equals(arg, "--yes", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "-y", StringComparison.OrdinalIgnoreCase))
                {
                    autoYes = true;
                }
                else if (string.Equals(arg, "--no-pause", StringComparison.OrdinalIgnoreCase))
                {
                    noPause = true;
                }
                else if (string.Equals(arg, "--allow-non-admin-test", StringComparison.OrdinalIgnoreCase))
                {
                    allowNonAdminTest = true;
                }
                else if (string.Equals(arg, "--path", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    customPaths.Add(args[++i]);
                }
                else if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(arg, "/?", StringComparison.OrdinalIgnoreCase))
                {
                    PrintHelp();
                    return 0;
                }
            }

            // Hard-block any UNC / File Server / Mapped Network path immediately before anything else
            if (customPaths.Count > 0)
            {
                for (int i = 0; i < customPaths.Count; i++)
                {
                    string norm;
                    string reason;
                    if (!LocalDiskGuard.ValidateCustomLocalPath(customPaths[i], out norm, out reason))
                    {
                        WriteColorLine(string.Format("[CHẶN AN TOÀN - BẢO VỆ FILE SERVER] Từ chối đường dẫn '{0}': {1}",
                            customPaths[i], reason), ConsoleColor.Red);
                        PauseIfInteractive(noPause);
                        return 2;
                    }
                }
            }

            string currentAccountName;
            bool isAdmin = CheckAdministrator(out currentAccountName);
            if (!isAdmin && !allowNonAdminTest)
            {
                if (!TryRelaunchAsAdmin(args))
                {
                    WriteColorLine("[LỖI] Tool BẮT BUỘC phải chạy bằng tài khoản Administrator / Domain Admin!", ConsoleColor.Red);
                    PauseIfInteractive(noPause);
                    return 1;
                }
                return 0;
            }

            try
            {
                SelfExePath = NormalizePath(Process.GetCurrentProcess().MainModule.FileName);
            }
            catch
            {
                SelfExePath = string.Empty;
            }

            PrintBanner(isAdmin, currentAccountName);

            List<string> blockedDrives;
            List<string> scanRoots;
            if (customPaths.Count > 0)
            {
                blockedDrives = new List<string>();
                scanRoots = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in customPaths)
                {
                    string norm;
                    string reason;
                    if (LocalDiskGuard.ValidateCustomLocalPath(raw, out norm, out reason))
                    {
                        if (seen.Add(norm)) scanRoots.Add(norm);
                    }
                }
            }
            else
            {
                scanRoots = LocalDiskGuard.GetStrictlyLocalFixedDrives(out blockedDrives);
            }

            if (scanRoots.Count == 0)
            {
                WriteColorLine("[!] Không tìm thấy ổ cứng vật lý cục bộ hợp lệ trên máy này để quét.", ConsoleColor.Yellow);
                PauseIfInteractive(noPause);
                return 1;
            }

            InitializePathRules(scanRoots);

            Console.WriteLine("Các ổ cứng vật lý trên máy sẽ quét:");
            foreach (string root in scanRoots)
            {
                Console.Write("  -> ");
                WriteColor(root, ConsoleColor.Cyan);
                try
                {
                    DriveInfo di = new DriveInfo(Path.GetPathRoot(root));
                    if (di.IsReady && string.Equals(NormalizePath(di.RootDirectory.FullName), NormalizePath(root), StringComparison.OrdinalIgnoreCase))
                    {
                        Console.Write("  ({0} trống / {1} - {2})",
                            FormatBytes(di.AvailableFreeSpace),
                            FormatBytes(di.TotalSize),
                            di.DriveFormat);
                    }
                }
                catch
                {
                }
                Console.WriteLine();
            }

            if (blockedDrives.Count > 0)
            {
                Console.Write("  [Bảo vệ File Server] Đã khóa & bỏ qua ổ mạng: ");
                for (int i = 0; i < blockedDrives.Count; i++)
                {
                    if (i > 0) Console.Write(", ");
                    WriteColor(blockedDrives[i], ConsoleColor.Yellow);
                }
                Console.WriteLine();
            }
            Console.WriteLine();

            Stopwatch sw = Stopwatch.StartNew();
            RunParallelScan(scanRoots);
            sw.Stop();

            ClearProgressLine();
            WriteColorLine(string.Format("[HOÀN TẤT QUÉT] Thời gian: {0:0.00} giây | Đã duyệt: {1:N0} thư mục, {2:N0} tập tin.",
                sw.Elapsed.TotalSeconds, ScannedDirsCount, ScannedFilesCount), ConsoleColor.Green);
            Console.WriteLine();

            FoundFolders.Sort(delegate(TempFolderItem a, TempFolderItem b) { return b.SizeBytes.CompareTo(a.SizeBytes); });
            FoundFiles.Sort(delegate(TempFileItem a, TempFileItem b) { return b.SizeBytes.CompareTo(a.SizeBytes); });

            if (FoundFolders.Count == 0 && FoundFiles.Count == 0)
            {
                WriteColorLine("Tuyệt vời! Không phát hiện file hoặc thư mục tạm nào cần dọn dẹp trên máy.", ConsoleColor.Green);
                PauseIfInteractive(noPause);
                return 0;
            }

            PrintScanSummary(false);

            if (scanOnly)
            {
                WriteColorLine("[Chế độ --scan-only] Chỉ quét và hiển thị kết quả, không thực hiện xóa.", ConsoleColor.Yellow);
                PauseIfInteractive(noPause);
                return 0;
            }

            bool confirmed = autoYes;
            if (!autoYes)
            {
                confirmed = AskConfirmation();
            }
            else
            {
                WriteColorLine("[Tự động xác nhận --yes] Bắt đầu dọn dẹp...", ConsoleColor.Yellow);
            }

            if (!confirmed)
            {
                Console.WriteLine();
                WriteColorLine("[ĐÃ HỦY] Không có file hoặc thư mục nào bị xóa.", ConsoleColor.Yellow);
                PauseIfInteractive(noPause);
                return 0;
            }

            Console.WriteLine();
            WriteColorLine("Đang tiến hành dọn dẹp toàn bộ file/thư mục tạm trên ổ cứng cục bộ...", ConsoleColor.Cyan);
            Stopwatch cleanSw = Stopwatch.StartNew();
            DeleteStats stats = ExecuteCleanup();
            cleanSw.Stop();

            ClearProgressLine();
            Console.WriteLine("======================================================================");
            WriteColorLine("                   KẾT QUẢ DỌN DẸP HOÀN TẤT                           ", ConsoleColor.Green);
            Console.WriteLine("======================================================================");
            Console.WriteLine("  - File tạm đã xóa          : {0:N0} file", stats.DeletedFiles);
            Console.WriteLine("  - Thư mục tạm đã xóa       : {0:N0} thư mục", stats.DeletedFolders);
            Console.Write("  - Dung lượng đã giải phóng : ");
            WriteColorLine(FormatBytes(stats.FreedBytes), ConsoleColor.Green);
            if (stats.SkippedLocked > 0)
            {
                Console.Write("  - Đang bận / được bảo vệ   : ");
                WriteColorLine(string.Format("{0:N0} mục (đang mở bởi Windows hoặc ứng dụng khác)", stats.SkippedLocked), ConsoleColor.Yellow);
            }
            Console.WriteLine("  - Thời gian xử lý          : {0:0.00} giây", cleanSw.Elapsed.TotalSeconds);
            Console.WriteLine("======================================================================");

            PauseIfInteractive(noPause);
            return 0;
        }

        private static void SetupConsoleEncoding()
        {
            try
            {
                NativeMethods.SetConsoleOutputCP(65001);
                NativeMethods.SetConsoleCP(65001);
                Console.OutputEncoding = Encoding.UTF8;
                Console.InputEncoding = Encoding.UTF8;
                Console.Title = "TempCleaner (Administrator) - Chỉ Quét Ổ Cứng Cục Bộ";
            }
            catch
            {
            }
        }

        private static bool CheckAdministrator(out string accountName)
        {
            accountName = "Unknown";
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    accountName = identity.Name;
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool TryRelaunchAsAdmin(string[] args)
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < args.Length; i++)
                {
                    if (i > 0) sb.Append(' ');
                    if (args[i].IndexOf(' ') >= 0 || args[i].IndexOf('"') >= 0)
                    {
                        sb.Append('"').Append(args[i].Replace("\"", "\\\"")).Append('"');
                    }
                    else
                    {
                        sb.Append(args[i]);
                    }
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = sb.ToString();
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void PrintBanner(bool isAdmin, string accountName)
        {
            Console.WriteLine("======================================================================");
            WriteColorLine("       TOOL DÒ QUÉT & DỌN DẸP FILE / THƯ MỤC TẠM (ADMIN ONLY)         ", ConsoleColor.Cyan);
            Console.WriteLine("======================================================================");
            Console.Write("  Tài khoản chạy  : ");
            WriteColorLine(accountName, ConsoleColor.White);
            Console.Write("  Quyền thực thi  : ");
            if (isAdmin)
            {
                WriteColorLine("ADMINISTRATOR (Đã kích hoạt)", ConsoleColor.Green);
            }
            else
            {
                WriteColorLine("TEST MODE (Không có quyền Admin)", ConsoleColor.Yellow);
            }
            Console.Write("  Cô lập an toàn  : ");
            WriteColorLine("CHỈ Ổ CỨNG VẬT LÝ TRÊN MÁY (Khóa 100% File Server / Ổ mạng)", ConsoleColor.Green);
            Console.WriteLine("  Tiêu chí quét   : Thư mục [tmp, temp, _tmp, ~tmp, *.tmp, *.temp, Prefetch]");
            Console.WriteLine("                    & Tập tin [*.tmp, *.temp, *._mp, ~$*]");
            Console.WriteLine("  Bảo vệ hệ thống : Lõi Windows (System32, WinSxS, CSC Offline Files...)");
            Console.WriteLine("======================================================================");
            Console.WriteLine();
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Cách dùng: TempCleaner.exe [tùy chọn]  (Bắt buộc quyền Administrator)");
            Console.WriteLine("  (Mặc định)        Quét tất cả ổ cứng vật lý trên máy & hỏi xác nhận [Y/N]");
            Console.WriteLine("  --path <thư_mục>  Chỉ quét một ổ cứng/thư mục cục bộ chỉ định (chặn UNC/ổ mạng)");
            Console.WriteLine("  --scan-only       Chỉ dò quét và thống kê dung lượng, không xóa");
            Console.WriteLine("  --yes, -y         Tự động xác nhận xóa không cần bấm Y");
            Console.WriteLine("  --no-pause        Không dừng chờ nhấn phím khi kết thúc");
        }

        private static void InitializePathRules(List<string> scanRoots)
        {
            ProtectedCoreDirs.Clear();
            ProtectedRootFiles.Clear();
            KeepContainerDirs.Clear();
            SpecialTempDirs.Clear();

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(winDir))
            {
                string[] coreWinSubdirs = new string[]
                {
                    "WinSxS",
                    "System32",
                    "SysWOW64",
                    "SysArm64",
                    "servicing",
                    "Boot",
                    "Installer",
                    "Microsoft.NET",
                    "SystemApps",
                    "SystemResources",
                    "assembly",
                    "Fonts",
                    "INF",
                    "PolicyDefinitions",
                    "rescache",
                    "schemas",
                    "security",
                    "CSC" // Active Directory Offline Files / Folder Redirection cache - NEVER touch!
                };

                foreach (string sub in coreWinSubdirs)
                {
                    AddProtectedDir(Path.Combine(winDir, sub));
                }

                string winTemp = NormalizePath(Path.Combine(winDir, "Temp"));
                string sysTemp = NormalizePath(Path.Combine(winDir, "SystemTemp"));
                string prefetch = NormalizePath(Path.Combine(winDir, "Prefetch"));

                KeepContainerDirs.Add(winTemp);
                KeepContainerDirs.Add(sysTemp);
                KeepContainerDirs.Add(prefetch);

                SpecialTempDirs.Add(winTemp);
                SpecialTempDirs.Add(sysTemp);
                SpecialTempDirs.Add(prefetch);

                string sysDrive = Path.GetPathRoot(winDir);
                if (!string.IsNullOrEmpty(sysDrive))
                {
                    AddProtectedDir(Path.Combine(sysDrive, "Boot"));
                    AddProtectedDir(Path.Combine(sysDrive, "EFI"));
                    AddProtectedDir(Path.Combine(sysDrive, "Recovery"));
                }
            }

            HashSet<string> driveRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in scanRoots)
            {
                try
                {
                    string dr = Path.GetPathRoot(r);
                    if (!string.IsNullOrEmpty(dr)) driveRoots.Add(dr);
                }
                catch { }
            }

            foreach (string dr in driveRoots)
            {
                AddProtectedDir(Path.Combine(dr, "System Volume Information"));
                AddProtectedDir(Path.Combine(dr, "$Recycle.Bin"));
                AddProtectedDir(Path.Combine(dr, "$Extend"));
                AddProtectedDir(Path.Combine(dr, "$WinREAgent"));
                AddProtectedDir(Path.Combine(dr, "Recovery"));
                AddProtectedDir(Path.Combine(dr, "Config.Msi"));

                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "DumpStack.log.tmp")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "DumpStack.log")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "pagefile.sys")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "hiberfil.sys")));
                ProtectedRootFiles.Add(NormalizePath(Path.Combine(dr, "swapfile.sys")));
            }

            // Only accept environment TEMP paths if they strictly reside on local fixed drives
            AddSafeLocalEnvTempDir(Path.GetTempPath());
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TEMP"));
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TMP"));
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TEMP", EnvironmentVariableTarget.User));
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TMP", EnvironmentVariableTarget.User));
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TEMP", EnvironmentVariableTarget.Machine));
            AddSafeLocalEnvTempDir(Environment.GetEnvironmentVariable("TMP", EnvironmentVariableTarget.Machine));
        }

        private static void AddProtectedDir(string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                ProtectedCoreDirs.Add(NormalizePath(path));
            }
        }

        private static void AddSafeLocalEnvTempDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string norm;
                string reason;
                if (!LocalDiskGuard.ValidateCustomLocalPath(path, out norm, out reason))
                {
                    return; // Ignore if env var points to a network share
                }
                string root = NormalizePath(Path.GetPathRoot(norm));
                string win = NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                if (!string.Equals(norm, root, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(norm, win, StringComparison.OrdinalIgnoreCase) &&
                    !ProtectedCoreDirs.Contains(norm))
                {
                    KeepContainerDirs.Add(norm);
                    SpecialTempDirs.Add(norm);
                }
            }
            catch
            {
            }
        }

        private static void RunParallelScan(List<string> scanRoots)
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
                foreach (string root in scanRoots)
                {
                    string rejectReason;
                    if (!LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(root), out rejectReason))
                    {
                        continue;
                    }

                    string norm = NormalizePath(root);
                    if (ProtectedCoreDirs.Contains(norm))
                    {
                        continue;
                    }

                    string dirName = GetDirectoryNameOnly(norm);
                    if (IsTempFolder(dirName, norm))
                    {
                        MeasureAndRecordTempFolder(norm);
                    }
                    else
                    {
                        WorkQueue.Enqueue(norm);
                    }
                }
            }

            int workerCount = Math.Min(Math.Max(Environment.ProcessorCount * 2, 4), 16);
            Thread[] workers = new Thread[workerCount];
            ManualResetEvent doneSignal = new ManualResetEvent(false);

            for (int i = 0; i < workerCount; i++)
            {
                workers[i] = new Thread(ScannerWorkerLoop);
                workers[i].IsBackground = true;
                workers[i].Start();
            }

            Thread progressThread = new Thread(delegate()
            {
                while (!doneSignal.WaitOne(150))
                {
                    PrintLiveScanProgress();
                }
            });
            progressThread.IsBackground = true;
            progressThread.Start();

            for (int i = 0; i < workerCount; i++)
            {
                workers[i].Join();
            }

            doneSignal.Set();
            progressThread.Join();
        }

        private static void ScannerWorkerLoop()
        {
            while (true)
            {
                string currentDir = null;
                lock (QueueLock)
                {
                    while (WorkQueue.Count == 0 && ActiveWorkers > 0)
                    {
                        Monitor.Wait(QueueLock);
                    }
                    if (WorkQueue.Count == 0 && ActiveWorkers == 0)
                    {
                        break;
                    }
                    currentDir = WorkQueue.Dequeue();
                    ActiveWorkers++;
                }

                try
                {
                    ScanSingleDirectory(currentDir);
                }
                catch
                {
                }
                finally
                {
                    lock (QueueLock)
                    {
                        ActiveWorkers--;
                        if (WorkQueue.Count == 0 && ActiveWorkers == 0)
                        {
                            Monitor.PulseAll(QueueLock);
                        }
                    }
                }
            }
        }

        private static void ScanSingleDirectory(string dirPath)
        {
            Interlocked.Increment(ref ScannedDirsCount);

            string searchSpec = MakeLongSearchPattern(dirPath);
            NativeMethods.WIN32_FIND_DATAW data;
            IntPtr hFind = NativeMethods.FindFirstFileExW(
                searchSpec,
                NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic,
                out data,
                NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                IntPtr.Zero,
                NativeMethods.FIND_FIRST_EX_LARGE_FETCH);

            if (hFind == NativeMethods.INVALID_HANDLE_VALUE)
            {
                return;
            }

            List<string> subDirsToEnqueue = null;
            List<TempFileItem> localFiles = null;

            try
            {
                do
                {
                    string name = data.cFileName;
                    if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                    {
                        continue;
                    }

                    uint attrs = data.dwFileAttributes;
                    // Strictly skip all Symlinks / NTFS Junctions / DFS Links / Cloud Sync stubs
                    if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                    {
                        continue;
                    }

                    string childFullPath = CombineNormalized(dirPath, name);
                    bool isDir = (attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0;

                    if (isDir)
                    {
                        if (ProtectedCoreDirs.Contains(childFullPath))
                        {
                            continue;
                        }

                        if (IsTempFolder(name, childFullPath))
                        {
                            MeasureAndRecordTempFolder(childFullPath);
                        }
                        else
                        {
                            if (subDirsToEnqueue == null) subDirsToEnqueue = new List<string>();
                            subDirsToEnqueue.Add(childFullPath);
                        }
                    }
                    else
                    {
                        Interlocked.Increment(ref ScannedFilesCount);

                        if (ProtectedRootFiles.Contains(childFullPath))
                        {
                            continue;
                        }
                        if (!string.IsNullOrEmpty(SelfExePath) &&
                            string.Equals(childFullPath, SelfExePath, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (IsTempFile(name))
                        {
                            long size = GetFileSize(data);
                            TempFileItem item = new TempFileItem();
                            item.Path = childFullPath;
                            item.SizeBytes = size;

                            if (localFiles == null) localFiles = new List<TempFileItem>();
                            localFiles.Add(item);
                            Interlocked.Add(ref TotalMatchedBytes, size);
                        }
                    }
                }
                while (NativeMethods.FindNextFileW(hFind, out data));
            }
            finally
            {
                NativeMethods.FindClose(hFind);
            }

            if (localFiles != null && localFiles.Count > 0)
            {
                lock (ResultsLock)
                {
                    FoundFiles.AddRange(localFiles);
                }
            }

            if (subDirsToEnqueue != null && subDirsToEnqueue.Count > 0)
            {
                lock (QueueLock)
                {
                    for (int i = 0; i < subDirsToEnqueue.Count; i++)
                    {
                        WorkQueue.Enqueue(subDirsToEnqueue[i]);
                    }
                    Monitor.PulseAll(QueueLock);
                }
            }
        }

        private static void MeasureAndRecordTempFolder(string tempRootPath)
        {
            long totalBytes = 0;
            int fileCount = 0;
            int subDirCount = 0;
            bool containsSelfExe = false;

            Stack<string> stack = new Stack<string>();
            stack.Push(tempRootPath);

            while (stack.Count > 0)
            {
                string current = stack.Pop();
                Interlocked.Increment(ref ScannedDirsCount);

                string searchSpec = MakeLongSearchPattern(current);
                NativeMethods.WIN32_FIND_DATAW data;
                IntPtr hFind = NativeMethods.FindFirstFileExW(
                    searchSpec,
                    NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out data,
                    NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeMethods.FIND_FIRST_EX_LARGE_FETCH);

                if (hFind == NativeMethods.INVALID_HANDLE_VALUE)
                {
                    continue;
                }

                try
                {
                    do
                    {
                        string name = data.cFileName;
                        if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                        {
                            continue;
                        }

                        uint attrs = data.dwFileAttributes;
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                        {
                            continue;
                        }

                        string childPath = CombineNormalized(current, name);
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (!ProtectedCoreDirs.Contains(childPath))
                            {
                                subDirCount++;
                                stack.Push(childPath);
                            }
                        }
                        else
                        {
                            Interlocked.Increment(ref ScannedFilesCount);
                            if (!string.IsNullOrEmpty(SelfExePath) &&
                                string.Equals(childPath, SelfExePath, StringComparison.OrdinalIgnoreCase))
                            {
                                containsSelfExe = true;
                                continue;
                            }
                            fileCount++;
                            totalBytes += GetFileSize(data);
                        }
                    }
                    while (NativeMethods.FindNextFileW(hFind, out data));
                }
                finally
                {
                    NativeMethods.FindClose(hFind);
                }
            }

            bool keepRoot = containsSelfExe || ShouldKeepTempRootContainer(tempRootPath);
            if (keepRoot && fileCount == 0 && subDirCount == 0)
            {
                return;
            }

            TempFolderItem folderItem = new TempFolderItem();
            folderItem.Path = tempRootPath;
            folderItem.SizeBytes = totalBytes;
            folderItem.NestedFileCount = fileCount;
            folderItem.NestedDirCount = subDirCount;
            folderItem.KeepRootContainer = keepRoot;

            Interlocked.Add(ref TotalMatchedBytes, totalBytes);

            lock (ResultsLock)
            {
                FoundFolders.Add(folderItem);
            }
        }

        private static bool IsTempFolder(string folderName, string normalizedFullPath)
        {
            if (SpecialTempDirs.Contains(normalizedFullPath))
            {
                return true;
            }

            if (string.Equals(folderName, "tmp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(folderName, "temp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(folderName, "_tmp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(folderName, "~tmp", StringComparison.OrdinalIgnoreCase) ||
                folderName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                folderName.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
            {
                if (FileExistsWin32(CombineNormalized(normalizedFullPath, "package.json")))
                {
                    return false;
                }
                return true;
            }

            return false;
        }

        private static bool ShouldKeepTempRootContainer(string normalizedFullPath)
        {
            if (KeepContainerDirs.Contains(normalizedFullPath))
            {
                return true;
            }

            if (normalizedFullPath.EndsWith(@"\AppData\Local\Temp", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (normalizedFullPath.EndsWith(@"\AC\Temp", StringComparison.OrdinalIgnoreCase) &&
                normalizedFullPath.IndexOf(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            string folderName = GetDirectoryNameOnly(normalizedFullPath);
            if (!folderName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                !folderName.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
            {
                if (normalizedFullPath.IndexOf(@":\Program Files\", StringComparison.OrdinalIgnoreCase) == 1 ||
                    normalizedFullPath.IndexOf(@":\Program Files (x86)\", StringComparison.OrdinalIgnoreCase) == 1 ||
                    normalizedFullPath.IndexOf(@":\ProgramData\", StringComparison.OrdinalIgnoreCase) == 1)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsTempFile(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            if (fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".temp", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith("._mp", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (fileName.StartsWith("~$", StringComparison.Ordinal))
            {
                return true;
            }

            return false;
        }

        private static void PrintScanSummary(bool showAll)
        {
            int folderPreviewLimit = showAll ? int.MaxValue : 35;
            int filePreviewLimit = showAll ? int.MaxValue : 35;

            long totalNestedFiles = 0;
            long totalFolderBytes = 0;
            for (int i = 0; i < FoundFolders.Count; i++)
            {
                totalNestedFiles += FoundFolders[i].NestedFileCount;
                totalFolderBytes += FoundFolders[i].SizeBytes;
            }

            long totalLooseFileBytes = 0;
            for (int i = 0; i < FoundFiles.Count; i++)
            {
                totalLooseFileBytes += FoundFiles[i].SizeBytes;
            }

            if (FoundFolders.Count > 0)
            {
                WriteColorLine(string.Format("--- THƯ MỤC TẠM PHÁT HIỆN ({0:N0} thư mục - {1}) ---",
                    FoundFolders.Count, FormatBytes(totalFolderBytes)), ConsoleColor.Yellow);

                int countToShow = Math.Min(FoundFolders.Count, folderPreviewLimit);
                for (int i = 0; i < countToShow; i++)
                {
                    TempFolderItem f = FoundFolders[i];
                    string note = f.KeepRootContainer ? " [dọn sạch bên trong]" : "";
                    Console.WriteLine("  [{0,10}] ({1,6:N0} file)  {2}{3}",
                        FormatBytes(f.SizeBytes), f.NestedFileCount, f.Path, note);
                }
                if (FoundFolders.Count > countToShow)
                {
                    Console.WriteLine("  ... và {0:N0} thư mục tạm khác (nhấn [L] ở bước xác nhận để xem tất cả).",
                        FoundFolders.Count - countToShow);
                }
                Console.WriteLine();
            }

            if (FoundFiles.Count > 0)
            {
                WriteColorLine(string.Format("--- FILE TẠM RỜI PHÁT HIỆN ({0:N0} file - {1}) ---",
                    FoundFiles.Count, FormatBytes(totalLooseFileBytes)), ConsoleColor.Yellow);

                int countToShow = Math.Min(FoundFiles.Count, filePreviewLimit);
                for (int i = 0; i < countToShow; i++)
                {
                    TempFileItem fi = FoundFiles[i];
                    Console.WriteLine("  [{0,10}]  {1}", FormatBytes(fi.SizeBytes), fi.Path);
                }
                if (FoundFiles.Count > countToShow)
                {
                    Console.WriteLine("  ... và {0:N0} file tạm khác (nhấn [L] ở bước xác nhận để xem tất cả).",
                        FoundFiles.Count - countToShow);
                }
                Console.WriteLine();
            }

            long grandTotalBytes = totalFolderBytes + totalLooseFileBytes;
            long grandTotalFiles = totalNestedFiles + FoundFiles.Count;

            Console.WriteLine("======================================================================");
            WriteColorLine("                        TỔNG KẾT DÒ QUÉT                              ", ConsoleColor.Cyan);
            Console.WriteLine("======================================================================");
            Console.WriteLine("  - Tổng thư mục tạm       : {0:N0} thư mục (chứa {1:N0} file bên trong)", FoundFolders.Count, totalNestedFiles);
            Console.WriteLine("  - Tổng file tạm rời      : {0:N0} file", FoundFiles.Count);
            Console.WriteLine("  - Tổng số file sẽ dọn    : {0:N0} file", grandTotalFiles);
            Console.Write("  - Tổng dung lượng tạm    : ");
            WriteColorLine(FormatBytes(grandTotalBytes), ConsoleColor.Yellow);
            Console.WriteLine("======================================================================");
        }

        private static bool AskConfirmation()
        {
            while (true)
            {
                Console.WriteLine();
                bool hasHiddenItems = (FoundFolders.Count > 35 || FoundFiles.Count > 35);
                if (hasHiddenItems)
                {
                    WriteColor("Bạn có muốn DỌN DẸP & XÓA TOÀN BỘ file/thư mục tạm trên? [Y = Xóa / N = Hủy / L = Xem hết]: ", ConsoleColor.White);
                }
                else
                {
                    WriteColor("Bạn có muốn DỌN DẸP & XÓA TOÀN BỘ file/thư mục tạm trên? [Y/N]: ", ConsoleColor.White);
                }

                string input;
                if (Console.IsInputRedirected)
                {
                    input = Console.ReadLine();
                    if (input == null) return false;
                    Console.WriteLine(input.Trim());
                }
                else
                {
                    ConsoleKeyInfo key = Console.ReadKey(false);
                    Console.WriteLine();
                    if (key.Key == ConsoleKey.Escape)
                    {
                        return false;
                    }
                    input = key.KeyChar.ToString();
                }

                input = input.Trim();
                if (string.Equals(input, "y", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(input, "yes", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (string.Equals(input, "n", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(input, "no", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (string.Equals(input, "l", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine();
                    PrintScanSummary(true);
                    continue;
                }

                WriteColorLine("Vui lòng nhấn phím Y (Đồng ý xóa) hoặc N (Hủy bỏ).", ConsoleColor.Yellow);
            }
        }

        private static DeleteStats ExecuteCleanup()
        {
            DeleteStats stats = new DeleteStats();
            int totalTargets = FoundFolders.Count + FoundFiles.Count;
            int processedTargets = 0;
            Stopwatch progressTimer = Stopwatch.StartNew();

            for (int i = 0; i < FoundFolders.Count; i++)
            {
                TempFolderItem folder = FoundFolders[i];
                string rejectReason;
                if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(folder.Path), out rejectReason))
                {
                    CleanTempDirectoryRecursive(folder.Path, folder.KeepRootContainer, ref stats);
                }
                processedTargets++;

                if (progressTimer.ElapsedMilliseconds >= 120)
                {
                    PrintCleanProgress(processedTargets, totalTargets, stats);
                    progressTimer.Restart();
                }
            }

            for (int i = 0; i < FoundFiles.Count; i++)
            {
                TempFileItem file = FoundFiles[i];
                string rejectReason;
                if (LocalDiskGuard.IsStrictlyLocalFixedDrive(Path.GetPathRoot(file.Path), out rejectReason))
                {
                    if (TryDeleteFileSafeWin32(file.Path))
                    {
                        stats.DeletedFiles++;
                        stats.FreedBytes += file.SizeBytes;
                    }
                    else
                    {
                        stats.SkippedLocked++;
                    }
                }
                processedTargets++;

                if (progressTimer.ElapsedMilliseconds >= 120)
                {
                    PrintCleanProgress(processedTargets, totalTargets, stats);
                    progressTimer.Restart();
                }
            }

            return stats;
        }

        private static void CleanTempDirectoryRecursive(string rootDirPath, bool keepRootContainer, ref DeleteStats stats)
        {
            Stack<string> visitStack = new Stack<string>();
            Stack<string> deleteDirStack = new Stack<string>();
            visitStack.Push(rootDirPath);

            while (visitStack.Count > 0)
            {
                string currentDir = visitStack.Pop();

                // Re-verify directory is NOT a symlink/junction right before touching contents
                uint dirAttrs = NativeMethods.GetFileAttributesW(MakeLongPath(currentDir));
                if (dirAttrs == NativeMethods.INVALID_FILE_ATTRIBUTES ||
                    (dirAttrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    continue;
                }

                bool isRoot = string.Equals(currentDir, rootDirPath, StringComparison.OrdinalIgnoreCase);
                if (!isRoot || !keepRootContainer)
                {
                    deleteDirStack.Push(currentDir);
                }

                string searchSpec = MakeLongSearchPattern(currentDir);
                NativeMethods.WIN32_FIND_DATAW data;
                IntPtr hFind = NativeMethods.FindFirstFileExW(
                    searchSpec,
                    NativeMethods.FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out data,
                    NativeMethods.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeMethods.FIND_FIRST_EX_LARGE_FETCH);

                if (hFind == NativeMethods.INVALID_HANDLE_VALUE)
                {
                    continue;
                }

                try
                {
                    do
                    {
                        string name = data.cFileName;
                        if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                        {
                            continue;
                        }

                        uint attrs = data.dwFileAttributes;
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                        {
                            continue;
                        }

                        string childPath = CombineNormalized(currentDir, name);
                        if ((attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (!ProtectedCoreDirs.Contains(childPath))
                            {
                                visitStack.Push(childPath);
                            }
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(SelfExePath) &&
                                string.Equals(childPath, SelfExePath, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            long fileSize = GetFileSize(data);
                            if (TryDeleteFileSafeWin32(childPath))
                            {
                                stats.DeletedFiles++;
                                stats.FreedBytes += fileSize;
                            }
                            else
                            {
                                stats.SkippedLocked++;
                            }
                        }
                    }
                    while (NativeMethods.FindNextFileW(hFind, out data));
                }
                finally
                {
                    NativeMethods.FindClose(hFind);
                }
            }

            while (deleteDirStack.Count > 0)
            {
                string dirToDelete = deleteDirStack.Pop();
                if (TryDeleteDirectorySafeWin32(dirToDelete))
                {
                    stats.DeletedFolders++;
                }
            }
        }

        private static bool FileExistsWin32(string normalizedFilePath)
        {
            uint attrs = NativeMethods.GetFileAttributesW(MakeLongPath(normalizedFilePath));
            if (attrs == NativeMethods.INVALID_FILE_ATTRIBUTES)
            {
                return false;
            }
            return (attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) == 0;
        }

        private static bool TryDeleteFileSafeWin32(string path)
        {
            string longPath = MakeLongPath(path);
            uint attrs = NativeMethods.GetFileAttributesW(longPath);
            if (attrs == NativeMethods.INVALID_FILE_ATTRIBUTES ||
                (attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                return false;
            }

            if (NativeMethods.DeleteFileW(longPath))
            {
                return true;
            }

            NativeMethods.SetFileAttributesW(longPath, NativeMethods.FILE_ATTRIBUTE_NORMAL);
            return NativeMethods.DeleteFileW(longPath);
        }

        private static bool TryDeleteDirectorySafeWin32(string path)
        {
            string longPath = MakeLongPath(path);
            uint attrs = NativeMethods.GetFileAttributesW(longPath);
            if (attrs == NativeMethods.INVALID_FILE_ATTRIBUTES ||
                (attrs & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                return false;
            }

            if (NativeMethods.RemoveDirectoryW(longPath))
            {
                return true;
            }

            NativeMethods.SetFileAttributesW(longPath, NativeMethods.FILE_ATTRIBUTE_NORMAL);
            return NativeMethods.RemoveDirectoryW(longPath);
        }

        private static void PrintLiveScanProgress()
        {
            if (Console.IsOutputRedirected) return;
            int folderCount;
            int fileCount;
            lock (ResultsLock)
            {
                folderCount = FoundFolders.Count;
                fileCount = FoundFiles.Count;
            }
            long dirs = Interlocked.Read(ref ScannedDirsCount);
            long bytes = Interlocked.Read(ref TotalMatchedBytes);

            string msg = string.Format("\r[Đang quét...] Đã duyệt: {0:N0} thư mục | Phát hiện: {1:N0} folder tạm, {2:N0} file tạm ({3})   ",
                dirs, folderCount, fileCount, FormatBytes(bytes));
            TryWriteSingleLine(msg);
        }

        private static void PrintCleanProgress(int done, int total, DeleteStats stats)
        {
            if (Console.IsOutputRedirected) return;
            int pct = total > 0 ? (int)((long)done * 100 / total) : 100;
            string msg = string.Format("\r[Đang xóa {0,3}%] Đã xóa: {1:N0} file, {2:N0} folder | Giải phóng: {3}   ",
                pct, stats.DeletedFiles, stats.DeletedFolders, FormatBytes(stats.FreedBytes));
            TryWriteSingleLine(msg);
        }

        private static void TryWriteSingleLine(string text)
        {
            try
            {
                int width = Console.WindowWidth;
                if (width > 10 && text.Length >= width)
                {
                    text = text.Substring(0, width - 1);
                }
                Console.Write(text);
            }
            catch
            {
            }
        }

        private static void ClearProgressLine()
        {
            if (Console.IsOutputRedirected) return;
            try
            {
                int width = Console.WindowWidth;
                if (width > 2)
                {
                    Console.Write("\r" + new string(' ', width - 1) + "\r");
                }
            }
            catch
            {
                Console.WriteLine();
            }
        }

        private static long GetFileSize(NativeMethods.WIN32_FIND_DATAW data)
        {
            return ((long)data.nFileSizeHigh << 32) | (long)data.nFileSizeLow;
        }

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string p = path.Replace('/', '\\');
            if (p.Length > 3 && p.EndsWith("\\", StringComparison.Ordinal))
            {
                p = p.TrimEnd('\\');
            }
            return p;
        }

        private static string CombineNormalized(string dir, string name)
        {
            if (dir.EndsWith("\\", StringComparison.Ordinal))
            {
                return dir + name;
            }
            return dir + "\\" + name;
        }

        private static string GetDirectoryNameOnly(string normalizedPath)
        {
            int idx = normalizedPath.LastIndexOf('\\');
            if (idx < 0) return normalizedPath;
            if (idx == normalizedPath.Length - 1) return string.Empty;
            return normalizedPath.Substring(idx + 1);
        }

        public static string MakeLongPath(string normalizedPath)
        {
            if (normalizedPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return normalizedPath;
            }
            // Note: \\?\UNC\ intentionally NOT generated because network UNC paths are strictly forbidden
            return @"\\?\" + normalizedPath;
        }

        private static string MakeLongSearchPattern(string normalizedDirPath)
        {
            string lp = MakeLongPath(normalizedDirPath);
            if (lp.EndsWith("\\", StringComparison.Ordinal))
            {
                return lp + "*";
            }
            return lp + "\\*";
        }

        private static string FormatBytes(long bytes)
        {
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double val = bytes;
            int idx = 0;
            while (val >= 1024.0 && idx < units.Length - 1)
            {
                val /= 1024.0;
                idx++;
            }
            if (idx == 0)
            {
                return string.Format("{0} B", bytes);
            }
            return string.Format("{0:0.00} {1}", val, units[idx]);
        }

        private static void WriteColor(string text, ConsoleColor color)
        {
            ConsoleColor old = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write(text);
            Console.ForegroundColor = old;
        }

        private static void WriteColorLine(string text, ConsoleColor color)
        {
            ConsoleColor old = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.WriteLine(text);
            Console.ForegroundColor = old;
        }

        private static void PauseIfInteractive(bool noPause)
        {
            if (noPause || Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                return;
            }
            Console.WriteLine();
            Console.Write("Nhấn phím bất kỳ để thoát...");
            try
            {
                Console.ReadKey(true);
            }
            catch
            {
            }
            Console.WriteLine();
        }
    }
}
