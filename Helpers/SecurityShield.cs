using System;
using System.IO;
using System.Linq;

namespace FotoLabek.Helpers
{
    public static class SecurityShield
    {
        private const long MaxSafeImageBytes = 150L * 1024L * 1024L;

        private static readonly string[] BlockedExtensions =
        {
            ".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".scr", ".com", ".hta"
        };

        public static string GetShieldStatusText() => "🛡️ Tarcza OGŚ: Aktywna";

        public static bool ValidateImageFile(string filePath, out string reason)
        {
            reason = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                reason = "Pusta ścieżka pliku.";
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(filePath);
                if (!File.Exists(fullPath))
                {
                    reason = "Plik nie istnieje.";
                    return false;
                }

                string ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (BlockedExtensions.Contains(ext))
                {
                    reason = $"Zablokowano potencjalnie niebezpieczne rozszerzenie ({ext}).";
                    return false;
                }

                var info = new FileInfo(fullPath);
                if (info.Length == 0)
                {
                    reason = "Plik jest pusty (0 B).";
                    return false;
                }
                if (info.Length > MaxSafeImageBytes)
                {
                    reason = "Plik przekracza bezpieczny limit rozmiaru (150 MB).";
                    return false;
                }

                byte[] header = new byte[12];
                using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, header.Length);
                    if (read < 4)
                    {
                        reason = "Uszkodzony nagłówek pliku.";
                        return false;
                    }
                }

                if (header[0] == 0x4D && header[1] == 0x5A)
                {
                    reason = "Wykryto sygnaturę pliku wykonywalnego (MZ) podszytą pod obraz!";
                    return false;
                }

                bool isJpeg = header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
                bool isPng  = header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47;
                bool isBmp  = header[0] == 0x42 && header[1] == 0x4D;
                bool isTiff = (header[0] == 0x49 && header[1] == 0x49 && header[2] == 0x2A && header[3] == 0x00)
                           || (header[0] == 0x4D && header[1] == 0x4D && header[2] == 0x00 && header[3] == 0x2A);
                bool isWebp = header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
                           && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

                if (!isJpeg && !isPng && !isBmp && !isTiff && !isWebp)
                {
                    reason = "Nieprawidłowa sygnatura binarna obrazu (magic bytes).";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                reason = $"Błąd weryfikacji bezpieczeństwa: {ex.Message}";
                return false;
            }
        }

        public static bool ValidateCubeLutFile(string filePath, out string reason)
        {
            reason = string.Empty;
            if (!File.Exists(filePath))
            {
                reason = "Plik LUT nie istnieje.";
                return false;
            }
            var info = new FileInfo(filePath);
            if (info.Length > 25L * 1024L * 1024L)
            {
                reason = "Plik .cube przekracza limit 25 MB.";
                return false;
            }
            return true;
        }
    }
}
