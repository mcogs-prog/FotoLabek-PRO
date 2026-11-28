using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FotoLabek.Helpers
{
    public static class WiaScannerHelper
    {
        private const string WiaFormatBMP = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
        private const string WiaFormatPNG = "{B96B3CAF-0728-11D3-9D7B-0000F81EF32E}";
        private const string WiaFormatJPEG = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
        private const int WiaDeviceTypeScanner = 1;
        private const int WiaImageIntentColor = 1;
        private const int WiaImageBiasMaximizeQuality = 131072;

        /// <summary>
        /// Otwiera natywne okno skanowania Windows (WIA) i zapisuje zeskanowany obraz do pliku PNG/JPG.
        /// Zwraca ścieżkę do zapisanego pliku lub null, jeśli użytkownik anulował.
        /// </summary>
        public static string? ScanFromDevice(string targetDirectory)
        {
            Type? commonDialogType = Type.GetTypeFromProgID("WIA.CommonDialog");
            if (commonDialogType == null)
            {
                throw new PlatformNotSupportedException("Usługa Windows Image Acquisition (WIA) nie jest dostępna w tym systemie.");
            }

            dynamic? dialog = Activator.CreateInstance(commonDialogType);
            if (dialog == null) return null;

            try
            {
                // ShowAcquireImage(DeviceType, Intent, Bias, FormatID, AlwaysSelectDevice, UseCommonUI, CancelError)
                dynamic? imageFile = dialog.ShowAcquireImage(
                    WiaDeviceTypeScanner,
                    WiaImageIntentColor,
                    WiaImageBiasMaximizeQuality,
                    WiaFormatPNG,
                    false, // AlwaysSelectDevice (false = użyj domyślnego jeśli jest 1, lub pokaż wybór)
                    true,  // UseCommonUI
                    false  // CancelError (false = zwraca null zamiast rzucać wyjątek przy anulowaniu)
                );

                if (imageFile == null)
                {
                    return null;
                }

                Directory.CreateDirectory(targetDirectory);
                string ext = imageFile.FileExtension ?? "png";
                string fileName = $"Skan_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}";
                string fullPath = Path.Combine(targetDirectory, fileName);

                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }

                imageFile.SaveFile(fullPath);
                Marshal.ReleaseComObject(imageFile);

                return fullPath;
            }
            catch (COMException comEx)
            {
                // Kod 0x80210015 = brak podłączonego/wykrytego skanera WIA
                if ((uint)comEx.ErrorCode == 0x80210015)
                {
                    throw new InvalidOperationException("Nie wykryto żadnego aktywnego skanera WIA. Sprawdź połączenie USB/Wi-Fi oraz zasilanie skanera.");
                }
                if ((uint)comEx.ErrorCode == 0x80210064)
                {
                    return null; // Anulowano przez użytkownika
                }
                throw;
            }
            finally
            {
                if (dialog != null)
                {
                    Marshal.ReleaseComObject(dialog);
                }
            }
        }
    }
}
