using System.IO;

namespace TiaOpennessApp.Services
{
    /// <summary>
    /// Resol la ubicació del catàleg (Catalog.csv) de les ordres legades.
    /// Només s'usa la ruta configurada (argument de l'ordre o Import:CatalogPath / Export:CatalogPath
    /// d'appsettings.json), sempre que el fitxer o la seva carpeta existeixin. No hi ha ruta per defecte.
    /// </summary>
    public static class CatalogLocator
    {
        public const string CatalogFileName = "Catalog.csv";

        /// <summary>Ruta completa del catàleg configurada, o null si no n'hi ha cap de vàlida.</summary>
        public static string? Resolve(string? configuredPath = null)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
                return null;

            string full = Path.GetFullPath(configuredPath!);
            string? dir = Path.GetDirectoryName(full);
            if (File.Exists(full) || (dir != null && Directory.Exists(dir)))
                return full;

            return null;
        }
    }
}
