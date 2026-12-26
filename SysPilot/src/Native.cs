using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SysPilot
{
    public static class Native
    {
        // ---------- System / memory ----------
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [StructLayout(LayoutKind.Sequential)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable,
                SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pi, uint cb);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("ntdll.dll")]
        public static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int retLen);

        [DllImport("ntdll.dll")]
        public static extern int NtSetSystemInformation(int cls, ref int info, int len);

        // ---------- Privileges ----------
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr tok);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string sys, string name, out long luid);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct TOKEN_PRIVILEGES { public int Count; public long Luid; public int Attr; }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr tok, bool disableAll, ref TOKEN_PRIVILEGES n, int len, IntPtr prev, IntPtr retLen);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        public static bool EnablePrivilege(string name)
        {
            IntPtr tok;
            if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out tok)) return false;
            try
            {
                long luid;
                if (!LookupPrivilegeValue(null, name, out luid)) return false;
                var tp = new TOKEN_PRIVILEGES { Count = 1, Luid = luid, Attr = 2 };
                if (!AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)) return false;
                return Marshal.GetLastWin32Error() == 0;
            }
            finally { CloseHandle(tok); }
        }

        // ---------- Processes ----------
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);

        public static string GetProcessPath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int sz = sb.Capacity;
                if (QueryFullProcessImageName(h, 0, sb, ref sz)) return sb.ToString();
                return null;
            }
            finally { CloseHandle(h); }
        }

        // ---------- Recycle bin / DNS ----------
        [StructLayout(LayoutKind.Sequential)]
        public struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, int flags);

        [DllImport("dnsapi.dll")]
        public static extern bool DnsFlushResolverCache();
    }

    /// <summary>Authenticode verification (embedded signature or Windows catalog).</summary>
    internal static class Trust
    {
        static Guid ActionV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public int cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData;
            public int dwUIChoice; public int fdwRevocationChecks; public int dwUnionChoice; public IntPtr pInfo;
            public int dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference;
            public int dwProvFlags; public int dwUIContext; public IntPtr pSignatureSettings;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_FILE_INFO { public int cbStruct; public IntPtr pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_CATALOG_INFO
        {
            public int cbStruct; public int dwCatalogVersion; public IntPtr pcwszCatalogFilePath; public IntPtr pcwszMemberTag;
            public IntPtr pcwszMemberFilePath; public IntPtr hMemberFile; public IntPtr pbCalculatedFileHash;
            public int cbCalculatedFileHash; public IntPtr pcCatalogContext; public IntPtr hCatAdmin;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CATALOG_INFO { public int cbStruct; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string wszCatalogFile; }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminAcquireContext2(out IntPtr hCatAdmin, IntPtr pgSubsystem, [MarshalAs(UnmanagedType.LPWStr)] string hashAlg, IntPtr strongHashPolicy, int flags);

        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr hCatAdmin, IntPtr hFile, ref int cbHash, byte[] pbHash, int flags);

        [DllImport("wintrust.dll", SetLastError = true)]
        static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr hCatAdmin, byte[] pbHash, int cbHash, int flags, IntPtr phPrevCatInfo);

        [DllImport("wintrust.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptCATCatalogInfoFromContext(IntPtr hCatInfo, ref CATALOG_INFO psCatInfo, int flags);

        [DllImport("wintrust.dll")]
        static extern bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, int flags);

        [DllImport("wintrust.dll")]
        static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, int flags);

        /// <returns>0 = no valid signature, 1 = embedded signature, 2 = Windows catalog</returns>
        public static int Verify(string path, out string signer)
        {
            signer = null;
            try
            {
                if (VerifyEmbedded(path))
                {
                    try
                    {
                        var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path));
                        signer = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
                    }
                    catch { }
                    return 1;
                }
                if (VerifyCatalog(path)) return 2;
            }
            catch { }
            return 0;
        }

        static int CallVerify(int unionChoice, IntPtr info)
        {
            var wd = new WINTRUST_DATA();
            wd.cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA));
            wd.dwUIChoice = 2;               // WTD_UI_NONE
            wd.fdwRevocationChecks = 0;      // WTD_REVOKE_NONE
            wd.dwUnionChoice = unionChoice;
            wd.pInfo = info;
            wd.dwStateAction = 1;            // VERIFY
            wd.dwProvFlags = 0x1000 | 0x10;  // cache only url retrieval | revocation check none
            Guid g = ActionV2;
            int r = WinVerifyTrust(IntPtr.Zero, ref g, ref wd);
            wd.dwStateAction = 2;            // CLOSE
            WinVerifyTrust(IntPtr.Zero, ref g, ref wd);
            return r;
        }

        static bool VerifyEmbedded(string path)
        {
            IntPtr pPath = Marshal.StringToHGlobalUni(path);
            IntPtr pFi = IntPtr.Zero;
            try
            {
                var fi = new WINTRUST_FILE_INFO();
                fi.cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
                fi.pcwszFilePath = pPath;
                pFi = Marshal.AllocHGlobal(fi.cbStruct);
                Marshal.StructureToPtr(fi, pFi, false);
                return CallVerify(1, pFi) == 0;
            }
            finally
            {
                if (pFi != IntPtr.Zero) Marshal.FreeHGlobal(pFi);
                Marshal.FreeHGlobal(pPath);
            }
        }

        static bool VerifyCatalog(string path)
        {
            IntPtr hAdmin;
            if (!CryptCATAdminAcquireContext2(out hAdmin, IntPtr.Zero, "SHA256", IntPtr.Zero, 0)) return false;
            try
            {
                byte[] hash;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    IntPtr h = fs.SafeFileHandle.DangerousGetHandle();
                    int cb = 0;
                    CryptCATAdminCalcHashFromFileHandle2(hAdmin, h, ref cb, null, 0);
                    if (cb <= 0 || cb > 256) return false;
                    hash = new byte[cb];
                    if (!CryptCATAdminCalcHashFromFileHandle2(hAdmin, h, ref cb, hash, 0)) return false;
                }
                IntPtr hCat = CryptCATAdminEnumCatalogFromHash(hAdmin, hash, hash.Length, 0, IntPtr.Zero);
                if (hCat == IntPtr.Zero) return false;
                IntPtr pCat = IntPtr.Zero, pTag = IntPtr.Zero, pFile = IntPtr.Zero, pHash = IntPtr.Zero, pInfo = IntPtr.Zero;
                try
                {
                    var ci = new CATALOG_INFO();
                    ci.cbStruct = Marshal.SizeOf(typeof(CATALOG_INFO));
                    if (!CryptCATCatalogInfoFromContext(hCat, ref ci, 0)) return false;
                    string tag = BitConverter.ToString(hash).Replace("-", "");
                    pCat = Marshal.StringToHGlobalUni(ci.wszCatalogFile);
                    pTag = Marshal.StringToHGlobalUni(tag);
                    pFile = Marshal.StringToHGlobalUni(path);
                    pHash = Marshal.AllocHGlobal(hash.Length);
                    Marshal.Copy(hash, 0, pHash, hash.Length);
                    var cat = new WINTRUST_CATALOG_INFO();
                    cat.cbStruct = Marshal.SizeOf(typeof(WINTRUST_CATALOG_INFO));
                    cat.pcwszCatalogFilePath = pCat;
                    cat.pcwszMemberTag = pTag;
                    cat.pcwszMemberFilePath = pFile;
                    cat.pbCalculatedFileHash = pHash;
                    cat.cbCalculatedFileHash = hash.Length;
                    cat.hCatAdmin = hAdmin;
                    pInfo = Marshal.AllocHGlobal(cat.cbStruct);
                    Marshal.StructureToPtr(cat, pInfo, false);
                    return CallVerify(2, pInfo) == 0;
                }
                finally
                {
                    foreach (var p in new[] { pCat, pTag, pFile, pHash, pInfo })
                        if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
                    CryptCATAdminReleaseCatalogContext(hAdmin, hCat, 0);
                }
            }
            finally { CryptCATAdminReleaseContext(hAdmin, 0); }
        }
    }
}

