using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SmartVehicleAccess.Core.Security
{
    internal static class DpapiNative
    {
        private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DATA_BLOB
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DATA_BLOB pDataIn,
            string? szDataDescr,
            ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DATA_BLOB pDataIn,
            IntPtr ppszDataDescr,
            ref DATA_BLOB pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DATA_BLOB pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static byte[] ProtectCurrentUser(byte[] plainBytes, byte[] entropy)
        {
            var inBlob = CreateBlob(plainBytes);
            var entBlob = CreateBlob(entropy);
            var outBlob = default(DATA_BLOB);
            try
            {
                bool ok = CryptProtectData(
                    ref inBlob,
                    "SmartVehicleAccess",
                    ref entBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN,
                    out outBlob);
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());

                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                FreePinnedBlob(ref inBlob);
                FreePinnedBlob(ref entBlob);
                if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            }
        }

        public static byte[] UnprotectCurrentUser(byte[] cipherBytes, byte[] entropy)
        {
            var inBlob = CreateBlob(cipherBytes);
            var entBlob = CreateBlob(entropy);
            var outBlob = default(DATA_BLOB);
            try
            {
                bool ok = CryptUnprotectData(
                    ref inBlob,
                    IntPtr.Zero,
                    ref entBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN,
                    out outBlob);
                if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());

                byte[] result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                return result;
            }
            finally
            {
                FreePinnedBlob(ref inBlob);
                FreePinnedBlob(ref entBlob);
                if (outBlob.pbData != IntPtr.Zero)
                {
                    // Zero sensitive decrypted native memory before freeing
                    for (int i = 0; i < outBlob.cbData; i++) Marshal.WriteByte(outBlob.pbData, i, 0);
                    LocalFree(outBlob.pbData);
                }
            }
        }

        private static DATA_BLOB CreateBlob(byte[] bytes)
        {
            if (bytes.Length == 0) return new DATA_BLOB { cbData = 0, pbData = IntPtr.Zero };
            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            return new DATA_BLOB { cbData = bytes.Length, pbData = ptr };
        }

        private static void FreePinnedBlob(ref DATA_BLOB blob)
        {
            if (blob.pbData != IntPtr.Zero)
            {
                for (int i = 0; i < blob.cbData; i++) Marshal.WriteByte(blob.pbData, i, 0);
                Marshal.FreeHGlobal(blob.pbData);
                blob.pbData = IntPtr.Zero;
                blob.cbData = 0;
            }
        }
    }

    public interface ICredentialStore
    {
        void SetSecret(string key, string secret);
        string? GetSecret(string key);
        void DeleteSecret(string key);
        bool HasSecret(string key);

        void SetCameraPassword(string cameraId, string password);
        string? GetCameraPassword(string cameraId);
        void DeleteCameraPassword(string cameraId);
        bool HasCameraPassword(string cameraId);
    }

    /// <summary>
    /// Stores camera and API credentials protected with Windows DPAPI (CurrentUser scope).
    /// Secrets are never stored in plaintext, XML, logs, or error text.
    /// </summary>
    public sealed class DpapiCredentialStore : ICredentialStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SmartVehicleAccess.CameraCredentials.v1");
        private readonly string _secretsFilePath;
        private readonly object _gate = new object();

        public DpapiCredentialStore(string? baseDirectory = null)
        {
            string dir = baseDirectory
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Smart Vehicle Access");
            _secretsFilePath = Path.Combine(dir, "secrets.dat");
        }

        public string SecretsFilePath => _secretsFilePath;

        public void SetCameraPassword(string cameraId, string password)
        {
            if (string.IsNullOrWhiteSpace(cameraId)) throw new ArgumentException("Camera ID is required.", nameof(cameraId));
            SetSecret(cameraId, password);
        }

        public string? GetCameraPassword(string cameraId) => GetSecret(cameraId);
        public void DeleteCameraPassword(string cameraId) => DeleteSecret(cameraId);
        public bool HasCameraPassword(string cameraId) => HasSecret(cameraId);

        public void SetSecret(string key, string secret)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Secret key is required.", nameof(key));
            if (secret is null) throw new ArgumentNullException(nameof(secret));

            lock (_gate)
            {
                var map = LoadMapUnsafe();
                byte[] plain = Encoding.UTF8.GetBytes(secret);
                try
                {
                    byte[] encrypted = DpapiNative.ProtectCurrentUser(plain, Entropy);
                    map[key] = Convert.ToBase64String(encrypted);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
                SaveMapUnsafe(map);
            }
        }

        public string? GetSecret(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;

            lock (_gate)
            {
                var map = LoadMapUnsafe();
                if (!map.TryGetValue(key, out string? b64) || string.IsNullOrWhiteSpace(b64))
                {
                    return null;
                }

                byte[] encrypted = Convert.FromBase64String(b64);
                byte[] plain = DpapiNative.UnprotectCurrentUser(encrypted, Entropy);
                try
                {
                    return Encoding.UTF8.GetString(plain);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
        }

        public void DeleteSecret(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return;

            lock (_gate)
            {
                var map = LoadMapUnsafe();
                if (map.Remove(key))
                {
                    SaveMapUnsafe(map);
                }
            }
        }

        public bool HasSecret(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            lock (_gate)
            {
                var map = LoadMapUnsafe();
                return map.TryGetValue(key, out string? b64) && !string.IsNullOrWhiteSpace(b64);
            }
        }

        private Dictionary<string, string> LoadMapUnsafe()
        {
            if (!File.Exists(_secretsFilePath))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            string json = File.ReadAllText(_secretsFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private void SaveMapUnsafe(Dictionary<string, string> map)
        {
            string? dir = Path.GetDirectoryName(_secretsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmp = _secretsFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string json = JsonSerializer.Serialize(map);
            File.WriteAllText(tmp, json, Encoding.UTF8);
            if (File.Exists(_secretsFilePath))
            {
                File.Replace(tmp, _secretsFilePath, null);
            }
            else
            {
                File.Move(tmp, _secretsFilePath);
            }
        }
    }
}
