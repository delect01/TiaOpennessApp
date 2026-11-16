using System;
using System.IO;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Admin mode of TIAO Engineering (decided 2026-11-13): on when the shared settings point to a
    /// private catalog key file that holds the private part and matches the public key built into
    /// the application. A key made by anyone else does not match, so it does not give Admin mode
    /// (and catalogs signed with it are rejected by every app anyway).
    /// </summary>
    public static class TiaoAdmin
    {
        public static AdminCheck Check(TiaoSettings settings)
        {
            string? path = settings.PrivateKeyPath;
            if (string.IsNullOrWhiteSpace(path))
                return AdminCheck.User("no private catalog key configured");
            if (!File.Exists(path))
                return AdminCheck.User($"private key not found: {path}");

            CatalogKey key;
            try
            {
                key = CatalogKey.Load(path!);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException
                                       || ex is FormatException || ex is ArgumentException)
            {
                return AdminCheck.User($"private key not readable: {ex.Message}");
            }

            if (!key.HasPrivateKey)
                return AdminCheck.User("the key file has no private part (it is a public key)");
            CatalogKey? embedded = CatalogKey.Embedded;
            if (embedded == null)
                return AdminCheck.User("this build has no embedded public key to compare with");
            if (!string.Equals(embedded.KeyId, key.KeyId, StringComparison.OrdinalIgnoreCase))
                return AdminCheck.User($"key {key.KeyId} is not the catalog key of this application ({embedded.KeyId})");
            return new AdminCheck(true, $"Admin (catalog key {key.KeyId})");
        }
    }

    public sealed class AdminCheck
    {
        public AdminCheck(bool isAdmin, string description)
        {
            IsAdmin = isAdmin;
            Description = description;
        }

        public bool IsAdmin { get; }

        /// <summary>"Admin (catalog key …)" or the reason why the mode is User.</summary>
        public string Description { get; }

        public static AdminCheck User(string reason) => new AdminCheck(false, "User — " + reason);
    }
}
