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
        private const uint CRED_PERSIST_SESSION = 1;
        private const uint CRED_PERSIST_LOCAL_MACHINE = 2;
        private const uint CRED_PERSIST_ENTERPRISE = 3;
        private const int ERROR_NOT_FOUND = 1168;
        private const long MaxVaultFileBytes = 8L * 1024L * 1024L;
        private const int MaxBlobBytes = 4 * 1024 * 1024;
        private static readonly byte[] VaultMagic = Encoding.ASCII.GetBytes("AGYCV1");
        private static readonly byte[] VaultEntropy = Encoding.UTF8.GetBytes("AntigravitySwitcher.CredentialVault.v1");

        private static readonly string[] ManagedTargetsList = new string[]
        {
            "gemini:antigravity",
            "gemini:antigravity-unified"
        };

        public static string[] ManagedTargets
        {
            get { return (string[])ManagedTargetsList.Clone(); }
        }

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
            // Pre-validate ALL entries before issuing any CredWriteW/CredDeleteW calls
            var validated = new List<CredentialEntry>();
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entries != null)
            {
                foreach (CredentialEntry entry in entries)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.TargetName))
                    {
                        throw new InvalidOperationException("Credential snapshot contains a null or empty target name.");
                    }
                    if (!IsManagedTarget(entry.TargetName))
                    {
                        throw new InvalidOperationException("Refusing to write unmanaged credential target.");
                    }
                    if (!present.Add(entry.TargetName))
                    {
                        throw new InvalidOperationException("Duplicate credential target in snapshot.");
                    }
                    if (entry.Blob != null && entry.Blob.Length > MaxBlobBytes)
                    {
                        throw new InvalidOperationException("Credential blob exceeds maximum allowed size.");
                    }
                    validated.Add(entry);
                }
            }

            foreach (CredentialEntry entry in validated)
            {
                WriteGenericCredential(entry);
            }

            foreach (string target in ManagedTargetsList)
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
            WriteEncryptedAtomic(filePath, encrypted, backupPath);
        }

        private static bool IsExistingVaultReadable(string path)
        {
            try
            {
                List<CredentialEntry> existing = ReadAndDecryptVault(path);
                ClearEntriesInMemory(existing);
                return true;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException) { throw; }
            catch (UnauthorizedAccessException) { throw; }
            catch
            {
                return false;
            }
        }

        private static void WriteBackupAtomic(byte[] encrypted, string backupPath)
        {
            string bakTmp = backupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(bakTmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(encrypted, 0, encrypted.Length);
                    fs.Flush(true);
                }
                if (File.Exists(backupPath)) File.Replace(bakTmp, backupPath, null, true);
                else File.Move(bakTmp, backupPath);
            }
            catch
            {
                try { if (File.Exists(bakTmp)) File.Delete(bakTmp); } catch { }
            }
        }

        internal static List<CredentialEntry> LoadSnapshotFile(string filePath)
        {
            return ReadAndDecryptVaultWithRetry(filePath);
        }

        private static readonly byte[] SwitchJournalMagic = Encoding.ASCII.GetBytes("AGYSJ1");

        internal static void SaveSwitchJournalAtomic(string filePath, string previousActiveId, string targetId, List<CredentialEntry> entries)
        {
            List<CredentialEntry> safeEntries = entries ?? new List<CredentialEntry>();
            byte[] payloadBytes = SerializeEntries(safeEntries);
            byte[] envelope;
            try
            {
                using (var ms = new MemoryStream(payloadBytes.Length + 256))
                using (var bw = new BinaryWriter(ms, Encoding.UTF8))
                {
                    try
                    {
                        bw.Write(SwitchJournalMagic);
                        bw.Write((int)1);
                        bw.Write(previousActiveId ?? "");
                        bw.Write(targetId ?? "");
                        bw.Write(payloadBytes.Length);
                        bw.Write(payloadBytes);
                        bw.Flush();
                        envelope = ms.ToArray();
                    }
                    finally
                    {
                        try { byte[] b = ms.GetBuffer(); Array.Clear(b, 0, b.Length); } catch { }
                    }
                }
            }
            finally
            {
                Array.Clear(payloadBytes, 0, payloadBytes.Length);
            }

            byte[] encrypted;
            try
            {
                encrypted = ProtectedData.Protect(envelope, VaultEntropy, DataProtectionScope.CurrentUser);
            }
            finally
            {
                Array.Clear(envelope, 0, envelope.Length);
            }

            WriteEncryptedAtomic(filePath, encrypted, null);
        }

        internal static bool LoadSwitchJournal(string filePath, out string previousActiveId, out string targetId, out List<CredentialEntry> entries)
        {
            previousActiveId = "";
            targetId = "";
            entries = null;

            byte[] encrypted = ReadFileCappedWithRetry(filePath);
            byte[] plaintext = null;
            try
            {
                plaintext = ProtectedData.Unprotect(encrypted, VaultEntropy, DataProtectionScope.CurrentUser);
                bool isEnvelope = plaintext.Length >= SwitchJournalMagic.Length;
                if (isEnvelope)
                {
                    for (int i = 0; i < SwitchJournalMagic.Length; i++)
                    {
                        if (plaintext[i] != SwitchJournalMagic[i]) { isEnvelope = false; break; }
                    }
                }
                if (!isEnvelope)
                {
                    // Legacy v1.21-v1.22 raw AGYCV1 switch journal compatibility
                    entries = DeserializeEntries(plaintext);
                    return false;
                }
                using (var ms = new MemoryStream(plaintext))
                using (var br = new BinaryReader(ms, Encoding.UTF8))
                {
                    br.ReadBytes(SwitchJournalMagic.Length);
                    int ver = br.ReadInt32();
                    if (ver != 1) throw new InvalidDataException("Unsupported switch journal version: " + ver);
                    previousActiveId = br.ReadString();
                    targetId = br.ReadString();
                    int payloadLen = br.ReadInt32();
                    long remaining = ms.Length - ms.Position;
                    if (payloadLen < 0 || payloadLen > MaxVaultFileBytes || payloadLen > remaining)
                        throw new InvalidDataException("Invalid switch journal payload length.");
                    byte[] payload = br.ReadBytes(payloadLen);
                    try
                    {
                        if (payload.Length != payloadLen || ms.Position != ms.Length)
                            throw new InvalidDataException("Corrupt switch journal envelope.");
                        entries = DeserializeEntries(payload);
                    }
                    finally
                    {
                        Array.Clear(payload, 0, payload.Length);
                    }
                }
                return true;
            }
            finally
            {
                if (plaintext != null) Array.Clear(plaintext, 0, plaintext.Length);
                Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        private static byte[] ReadFileCappedWithRetry(string path)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (fs.Length > MaxVaultFileBytes)
                            throw new InvalidDataException("Vault file exceeds maximum allowed size.");
                        int len = (int)fs.Length;
                        byte[] buf = new byte[len];
                        int offset = 0;
                        while (offset < len)
                        {
                            int read = fs.Read(buf, offset, len - offset);
                            if (read <= 0) break;
                            offset += read;
                        }
                        if (offset != len)
                        {
                            Array.Clear(buf, 0, buf.Length);
                            throw new EndOfStreamException("Vault file could not be read completely.");
                        }
                        return buf;
                    }
                }
                catch (FileNotFoundException) { throw; }
                catch (DirectoryNotFoundException) { throw; }
                catch (IOException)
                {
                    if (attempt < 2) { System.Threading.Thread.Sleep(50 * (attempt + 1)); continue; }
                    throw;
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2) { System.Threading.Thread.Sleep(50 * (attempt + 1)); continue; }
                    throw;
                }
            }
            throw new IOException("Could not read file after retries.");
        }

        private static void WriteEncryptedAtomic(string filePath, byte[] encrypted, string backupPath)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool mainCommitted = false;
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(encrypted, 0, encrypted.Length);
                    fs.Flush(true);
                }
                bool backupWritable = !string.IsNullOrEmpty(backupPath);
                int attempts = 0;
                while (true)
                {
                    try
                    {
                        if (!mainCommitted)
                        {
                            if (File.Exists(filePath))
                            {
                                bool replaceBackup = backupWritable && IsExistingVaultReadable(filePath);
                                File.Replace(tempPath, filePath, replaceBackup ? backupPath : null, true);
                            }
                            else
                            {
                                File.Move(tempPath, filePath);
                            }
                            mainCommitted = true;
                        }
                        if (backupWritable && !File.Exists(backupPath))
                        {
                            WriteBackupAtomic(encrypted, backupPath);
                        }
                        break;
                    }
                    catch (IOException)
                    {
                        attempts++;
                        if (attempts >= 5) throw;
                        System.Threading.Thread.Sleep(50 * attempts);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        attempts++;
                        if (attempts >= 5) throw;
                        System.Threading.Thread.Sleep(50 * attempts);
                    }
                }
            }
            catch
            {
                if (!mainCommitted)
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }
                throw;
            }
            finally
            {
                Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        /// <summary>
        /// Loads encrypted vault for a profile. Returns null ONLY if neither main nor backup
        /// vault file exists (FileNotFoundException / DirectoryNotFoundException).
        /// Throws on ACL/IO errors or when existing vault files cannot be decrypted.
        /// </summary>
        public static List<CredentialEntry> LoadVault(string profileDir, out bool recoveredFromBackup)
        {
            recoveredFromBackup = false;
            string vaultPath = GetVaultFilePath(profileDir);
            string backupPath = GetVaultBackupPath(profileDir);

            bool mainMissing = false;
            Exception mainError = null;
            try
            {
                return ReadAndDecryptVaultWithRetry(vaultPath);
            }
            catch (FileNotFoundException)
            {
                mainMissing = true;
            }
            catch (DirectoryNotFoundException)
            {
                mainMissing = true;
            }
            catch (Exception ex)
            {
                mainError = ex;
            }

            bool backupMissing = false;
            Exception backupError = null;
            try
            {
                List<CredentialEntry> entries = ReadAndDecryptVaultWithRetry(backupPath);
                recoveredFromBackup = true;
                return entries;
            }
            catch (FileNotFoundException)
            {
                backupMissing = true;
            }
            catch (DirectoryNotFoundException)
            {
                backupMissing = true;
            }
            catch (Exception ex)
            {
                backupError = ex;
            }

            if (mainMissing && backupMissing)
            {
                return null;
            }

            throw new InvalidDataException(
                I18n.T("خواندن فایل نشست رمزگذاری‌شدهٔ پروفایل ناموفق بود.", "Failed to read the profile's encrypted session vault."),
                mainError ?? backupError
            );
        }

        private static List<CredentialEntry> ReadAndDecryptVaultWithRetry(string path)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    return ReadAndDecryptVault(path);
                }
                catch (FileNotFoundException) { throw; }
                catch (DirectoryNotFoundException) { throw; }
                catch (IOException)
                {
                    if (attempt < 2) { System.Threading.Thread.Sleep(50 * (attempt + 1)); continue; }
                    throw;
                }
                catch (UnauthorizedAccessException)
                {
                    if (attempt < 2) { System.Threading.Thread.Sleep(50 * (attempt + 1)); continue; }
                    throw;
                }
            }
            throw new IOException("Could not read vault file after retries.");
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
            byte[] encrypted;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > MaxVaultFileBytes)
                    throw new InvalidDataException("Vault file exceeds maximum allowed size.");
                int len = (int)fs.Length;
                encrypted = new byte[len];
                int offset = 0;
                while (offset < len)
                {
                    int read = fs.Read(encrypted, offset, len - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                if (offset != len)
                {
                    Array.Clear(encrypted, 0, encrypted.Length);
                    throw new EndOfStreamException("Vault file could not be read completely.");
                }
            }
            byte[] plaintext = null;
            try
            {
                plaintext = ProtectedData.Unprotect(encrypted, VaultEntropy, DataProtectionScope.CurrentUser);
                return DeserializeEntries(plaintext);
            }
            finally
            {
                if (plaintext != null) Array.Clear(plaintext, 0, plaintext.Length);
                Array.Clear(encrypted, 0, encrypted.Length);
            }
        }

        private static byte[] SerializeEntries(List<CredentialEntry> entries)
        {
            using (var ms = new MemoryStream(4096))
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
                var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        string target = br.ReadString();
                        string user = br.ReadString();
                        uint persist = br.ReadUInt32();
                        int blobLen = br.ReadInt32();
                        if (blobLen < 0 || blobLen > MaxBlobBytes)
                            throw new InvalidDataException("Invalid blob length.");
                        byte[] blob = blobLen > 0 ? br.ReadBytes(blobLen) : new byte[0];
                        if (blob.Length != blobLen)
                            throw new EndOfStreamException("Truncated vault entry blob.");

                        // Safety allowlist: only load managed Antigravity targets (no duplicates)
                        if (IsManagedTarget(target))
                        {
                            if (!seenTargets.Add(target))
                            {
                                Array.Clear(blob, 0, blob.Length);
                                throw new InvalidDataException("Duplicate managed target in vault.");
                            }
                            uint normalizedPersist = (persist == CRED_PERSIST_SESSION || persist == CRED_PERSIST_LOCAL_MACHINE || persist == CRED_PERSIST_ENTERPRISE)
                                ? persist
                                : CRED_PERSIST_LOCAL_MACHINE;
                            list.Add(new CredentialEntry
                            {
                                TargetName = target,
                                UserName = user,
                                Persist = normalizedPersist,
                                Blob = blob
                            });
                        }
                        else
                        {
                            Array.Clear(blob, 0, blob.Length);
                        }
                    }
                    if (ms.Position != ms.Length)
                        throw new InvalidDataException("Unexpected trailing bytes in vault.");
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
            foreach (string allowed in ManagedTargetsList)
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
                if (cred.CredentialBlobSize > (uint)MaxBlobBytes)
                    throw new InvalidDataException("Credential blob exceeds maximum allowed size.");
                if (cred.CredentialBlobSize > 0 && cred.CredentialBlob == IntPtr.Zero)
                    throw new InvalidDataException("Credential blob pointer is null.");
                byte[] blob = new byte[cred.CredentialBlobSize];
                if (cred.CredentialBlobSize > 0)
                {
                    Marshal.Copy(cred.CredentialBlob, blob, 0, (int)cred.CredentialBlobSize);
                }

                uint persist = (cred.Persist == CRED_PERSIST_SESSION || cred.Persist == CRED_PERSIST_LOCAL_MACHINE || cred.Persist == CRED_PERSIST_ENTERPRISE)
                    ? cred.Persist
                    : CRED_PERSIST_LOCAL_MACHINE;

                return new CredentialEntry
                {
                    TargetName = cred.TargetName ?? targetName,
                    UserName = cred.UserName ?? "",
                    Persist = persist,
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
                if (persist != CRED_PERSIST_SESSION && persist != CRED_PERSIST_LOCAL_MACHINE && persist != CRED_PERSIST_ENTERPRISE)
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
