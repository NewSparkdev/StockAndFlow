using System;
using System.IO;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Wpf.Platform
{
    /// <summary>
    /// Keeps the desktop's Pro licence in the data folder, encrypted for this Windows user so
    /// the file cannot simply be written by hand or copied to another account.
    /// </summary>
    public sealed class WpfLicenseStore : ILicenseStore
    {
        private readonly string _path;

        public WpfLicenseStore(IPathProvider paths)
        {
            _path = Path.Combine(paths.DataDirectory, "license.dat");
        }

        public string? Load()
        {
            try
            {
                if (!File.Exists(_path))
                    return null;

                var content = File.ReadAllText(_path).Trim();
                // Only our own encrypted format: the protector passes unmarked text through.
                if (!content.StartsWith(SecureCredentialService.EncryptedPrefix, StringComparison.Ordinal))
                    return null;
                return SecureCredentialService.Decrypt(content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
            {
                return null;
            }
        }

        public void Save(string? content)
        {
            try
            {
                if (string.IsNullOrEmpty(content))
                {
                    if (File.Exists(_path))
                        File.Delete(_path);
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.WriteAllText(_path, SecureCredentialService.Encrypt(content));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Pro still holds for this run; it just has to be entered again next time.
            }
        }
    }
}
