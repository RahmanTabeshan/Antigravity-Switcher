using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AntigravitySwitcher
{
    internal sealed class CredentialEntry
    {
        public string TargetName { get; set; }
        public string UserName { get; set; }
        public uint Persist { get; set; }
        public byte[] Blob { get; set; }
    }

    /// <summary>
    /// Reads/writes ONLY Antigravity's Windows Credential Manager generic entries
    /// in memory and persists per-profile snapshots encrypted with Windows DPAPI (CurrentUser).
    /// No credential contents or usernames are ever logged or written in plaintext.
    /// </summary>
    internal static class CredentialVault
    {
        private const uint CRED_TYPE_GENERIC = 1;
        private const uint CRED_PERSIST_LOCAL_MACHINE = 2;
        private const uint CRED_PERSIST_ENTERPRISE = 3;
        private const int ERROR_NOT_FOUND = 1168;
        private static readonly byte[] VaultMagic = Encoding.ASCII.GetBytes("AGYCV1");
        private static readonly byte[] VaultEntropy = Encoding.UTF8.GetBytes("AntigravitySwitcher.CredentialVault.v1");

        public static readonly string[] ManagedTargets = new string[]
        {
            "gemini:antigravity",
            "gemini:antigravity-unified"
        };

        public static string GetVaultFilePath(string profileDir)
        {
            return Path.Combine(profileDir, "credentials.dpapi");
        }

        public static string GetVaultBackupPath(string profileDir)
        {
            return Path.Combine(profileDir, "credentials.dpapi.bak");
        }

        public static bool HasSavedVault(string profileDir)
        {
            return File.Exists(GetVaultFilePath(profileDir)) || File.Exists(GetVaultBackupPath(profileDir));
        }

        public static List<CredentialEntry> ReadLiveCredentials()
        {
            var result = new List<CredentialEntry>();
            foreach (string target in ManagedTargets)
            {
                CredentialEntry entry = ReadGenericCredential(target);
                if (entry != null)
                {
                    result.Add(entry);
                }
            }
            return result;
        }

        public static void ApplyLiveCredentials(List<CredentialEntry> entries)
        {
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entries != null)
            {
                foreach (CredentialEntry entry in entries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.TargetName)) continue;
                    if (!IsManagedTarget(entry.TargetName))
                    {
                        throw new InvalidOperationException("Refusing to write unmanaged credential target.");
                    }
                    WriteGenericCredential(entry);
                    present.Add(entry.TargetName);
                }
            }

            foreach (string target in ManagedTargets)
            {
                if (!present.Contains(target))
                {
                    DeleteGenericCredential(target);
                }
            }
        }

        /// <summary>
        /// Saves a non-empty credential list atomically to credentials.dpapi (+ .bak).
        /// Intentionally ignores empty lists so a transient empty CredMan read cannot
        /// silently wipe an existing saved account session.
        /// </summary>
        public static void SaveVaultAtomic(string profileDir, List<CredentialEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            Directory.CreateDirectory(profileDir);
            SaveSnapshotFileAtomic(GetVaultFilePath(profileDir), entries, GetVaultBackupPath(profileDir));
        }

        /// <summary>
        /// Writes a DPAPI-encrypted credential snapshot file atomically.
        /// Unlike SaveVaultAtomic, allows empty lists (used by the QuotaSwap recovery journal
        /// to accurately record an empty live Credential Manager state).
        /// </summary>
        internal static void SaveSnapshotFileAtomic(string filePath, List<CredentialEntry> entries, string backupPath = null)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            List<CredentialEntry> safeEntries = entries ?? new List<CredentialEntry>();
            byte[] plaintext = SerializeEntries(safeEntries);
            byte[] encrypted;
            try
            {
                encrypted = ProtectedData.Protect(plaintext, VaultEntropy, DataProtectionScope.CurrentUser);
            }
            finally
            {
                Array.Clear(plaintext, 0, plaintext.Length);
            }

            string tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(encrypted, 0, encrypted.Length);
                    fs.Flush(true);
                }

                if (File.Exists(filePath))
                {
                    File.Replace(tempPath, filePath, backupPath, true);
                }
                else
                {
                    File.Move(tempPath, filePath);
                    if (!string.IsNullOrEmpty(backupPath))
                    {
                        File.Copy(filePath, backupPath, true);
                    }
                }
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
            finally
            {
                Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        internal static List<CredentialEntry> LoadSnapshotFile(string filePath)
        {
            return ReadAndDecryptVault(filePath);
        }

        /// <summary>
        /// Loads encrypted vault for a profile. Returns null if no vault exists yet (new profile).
        /// Throws if vault exists but cannot be decrypted from either main or backup file.
        /// </summary>
        public static List<CredentialEntry> LoadVault(string profileDir, out bool recoveredFromBackup)
        {
            recoveredFromBackup = false;
            string vaultPath = GetVaultFilePath(profileDir);
            string backupPath = GetVaultBackupPath(profileDir);

            if (!File.Exists(vaultPath) && !File.Exists(backupPath))
            {
                return null;
            }

            Exception lastError = null;
            if (File.Exists(vaultPath))
            {
                try
                {
                    return ReadAndDecryptVault(vaultPath);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (File.Exists(backupPath))
            {
                try
                {
                    List<CredentialEntry> entries = ReadAndDecryptVault(backupPath);
                    recoveredFromBackup = true;
                    return entries;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw new InvalidDataException(I18n.T("خواندن فایل نشست رمزگذاری‌شدهٔ پروفایل ناموفق بود.", "Failed to read the profile's encrypted session vault."), lastError);
        }

        public static void ClearEntriesInMemory(List<CredentialEntry> entries)
        {
            if (entries == null) return;
            foreach (CredentialEntry e in entries)
            {
                if (e != null && e.Blob != null)
                {
                    Array.Clear(e.Blob, 0, e.Blob.Length);
                }
            }
        }

        private static List<CredentialEntry> ReadAndDecryptVault(string path)
        {
            byte[] encrypted = File.ReadAllBytes(path);
            byte[] plaintext = ProtectedData.Unprotect(encrypted, VaultEntropy, DataProtectionScope.CurrentUser);
            try
            {
                return DeserializeEntries(plaintext);
            }
            finally
            {
                Array.Clear(plaintext, 0, plaintext.Length);
                Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        private static byte[] SerializeEntries(List<CredentialEntry> entries)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                try
                {
                    bw.Write(VaultMagic);
                    bw.Write((int)1); // schema version
                    bw.Write(entries.Count);
                    foreach (CredentialEntry e in entries)
                    {
                        bw.Write(e.TargetName ?? "");
                        bw.Write(e.UserName ?? "");
                        bw.Write(e.Persist);
                        byte[] blob = e.Blob ?? new byte[0];
                        bw.Write(blob.Length);
                        if (blob.Length > 0) bw.Write(blob);
                    }
                    bw.Flush();
                    return ms.ToArray();
                }
                finally
                {
                    try
                    {
                        byte[] backing = ms.GetBuffer();
                        Array.Clear(backing, 0, backing.Length);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static List<CredentialEntry> DeserializeEntries(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                byte[] magic = br.ReadBytes(VaultMagic.Length);
                if (magic.Length != VaultMagic.Length)
                    throw new InvalidDataException("Invalid vault header.");
                for (int i = 0; i < VaultMagic.Length; i++)
                {
                    if (magic[i] != VaultMagic[i])
                        throw new InvalidDataException("Invalid vault magic.");
                }

                int version = br.ReadInt32();
                if (version != 1)
                    throw new InvalidDataException("Unsupported vault version: " + version);

                int count = br.ReadInt32();
                if (count < 0 || count > 32)
                    throw new InvalidDataException("Invalid vault entry count.");

                var list = new List<CredentialEntry>(count);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        string target = br.ReadString();
                        string user = br.ReadString();
                        uint persist = br.ReadUInt32();
                        int blobLen = br.ReadInt32();
                        if (blobLen < 0 || blobLen > 4 * 1024 * 1024)
                            throw new InvalidDataException("Invalid blob length.");
                        byte[] blob = blobLen > 0 ? br.ReadBytes(blobLen) : new byte[0];
                        if (blob.Length != blobLen)
                            throw new EndOfStreamException("Truncated vault entry blob.");

                        // Safety allowlist: only load managed Antigravity targets
                        if (IsManagedTarget(target))
                        {
                            list.Add(new CredentialEntry
                            {
                                TargetName = target,
                                UserName = user,
                                Persist = persist == 0 ? CRED_PERSIST_LOCAL_MACHINE : persist,
                                Blob = blob
                            });
                        }
                        else
                        {
                            Array.Clear(blob, 0, blob.Length);
                        }
                    }
                    return list;
                }
                catch
                {
                    ClearEntriesInMemory(list);
                    throw;
                }
            }
        }

        private static bool IsManagedTarget(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return false;
            foreach (string allowed in ManagedTargets)
            {
                if (string.Equals(allowed, target, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static CredentialEntry ReadGenericCredential(string targetName)
        {
            IntPtr credPtr;
            if (!CredReadW(targetName, CRED_TYPE_GENERIC, 0, out credPtr))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == ERROR_NOT_FOUND)
                {
                    return null;
                }
                throw new Win32Exception(err, "CredReadW failed for managed credential target (error " + err + ").");
            }

            try
            {
                CREDENTIAL cred = (CREDENTIAL)Marshal.PtrToStructure(credPtr, typeof(CREDENTIAL));
                byte[] blob = new byte[cred.CredentialBlobSize];
                if (cred.CredentialBlobSize > 0 && cred.CredentialBlob != IntPtr.Zero)
                {
                    Marshal.Copy(cred.CredentialBlob, blob, 0, (int)cred.CredentialBlobSize);
                }

                return new CredentialEntry
                {
                    TargetName = cred.TargetName ?? targetName,
                    UserName = cred.UserName ?? "",
                    Persist = cred.Persist == 0 ? CRED_PERSIST_LOCAL_MACHINE : cred.Persist,
                    Blob = blob
                };
            }
            finally
            {
                CredFree(credPtr);
            }
        }

        private static void WriteGenericCredential(CredentialEntry entry)
        {
            byte[] blob = entry.Blob ?? new byte[0];
            IntPtr blobPtr = IntPtr.Zero;
            try
            {
                if (blob.Length > 0)
                {
                    blobPtr = Marshal.AllocCoTaskMem(blob.Length);
                    Marshal.Copy(blob, 0, blobPtr, blob.Length);
                }

                uint persist = entry.Persist;
                if (persist != CRED_PERSIST_LOCAL_MACHINE && persist != CRED_PERSIST_ENTERPRISE)
                {
                    persist = CRED_PERSIST_LOCAL_MACHINE;
                }

                var cred = new CREDENTIAL
                {
                    Flags = 0,
                    Type = CRED_TYPE_GENERIC,
                    TargetName = entry.TargetName,
                    Comment = null,
                    CredentialBlobSize = (uint)blob.Length,
                    CredentialBlob = blobPtr,
                    Persist = persist,
                    AttributeCount = 0,
                    Attributes = IntPtr.Zero,
                    TargetAlias = null,
                    UserName = string.IsNullOrEmpty(entry.UserName) ? null : entry.UserName
                };

                if (!CredWriteW(ref cred, 0))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new System.ComponentModel.Win32Exception(err, "CredWriteW failed for target " + entry.TargetName);
                }
            }
            finally
            {
                if (blobPtr != IntPtr.Zero)
                {
                    // Zero unmanaged copy before freeing
                    for (int i = 0; i < blob.Length; i++)
                    {
                        Marshal.WriteByte(blobPtr, i, 0);
                    }
                    Marshal.FreeCoTaskMem(blobPtr);
                }
            }
        }

        private static void DeleteGenericCredential(string targetName)
        {
            const int ERROR_NOT_FOUND = 1168;
            if (!CredDeleteW(targetName, CRED_TYPE_GENERIC, 0))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_NOT_FOUND)
                {
                    throw new System.ComponentModel.Win32Exception(err, "CredDeleteW failed for target " + targetName);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string TargetName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string TargetAlias;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string target, uint type, int reservedFlag, out IntPtr credentialPtr);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWriteW(ref CREDENTIAL userCredential, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDeleteW(string target, uint type, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = true)]
        private static extern void CredFree(IntPtr cred);
    }
}
