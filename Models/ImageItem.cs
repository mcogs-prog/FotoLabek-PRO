using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using FotoLabek.Helpers;

namespace FotoLabek.Models
{
    public class ImageItem : INotifyPropertyChanged
    {
        private bool _isFlagged;
        private bool _hasEdits;

        public string FilePath { get; set; } = string.Empty;
        public string FileName => System.IO.Path.GetFileName(FilePath);
        public long FileSizeBytes { get; set; }
        public string FileSizeFormatted => $"{FileSizeBytes / (1024.0 * 1024.0):F2} MB";
        public int Width { get; set; }
        public int Height { get; set; }
        public string Dimensions => $"{Width} × {Height}";
        public BitmapSource? Thumbnail { get; set; }

        public bool IsFlagged
        {
            get => _isFlagged;
            set
            {
                if (_isFlagged != value)
                {
                    _isFlagged = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFlagged)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlagVisibility)));
                }
            }
        }

        public bool HasEdits
        {
            get => _hasEdits;
            set
            {
                if (_hasEdits != value)
                {
                    _hasEdits = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasEdits)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditBadgeVisibility)));
                }
            }
        }

        public Visibility FlagVisibility => _isFlagged ? Visibility.Visible : Visibility.Collapsed;
        public Visibility EditBadgeVisibility => _hasEdits ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public class FolderNode
    {
        public string FullPath { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public ObservableCollection<FolderNode?> SubFolders { get; set; } = new();

        public FolderNode() { }

        public FolderNode(string path)
        {
            FullPath = path;
            Name = System.IO.Path.GetFileName(path);
            if (string.IsNullOrEmpty(Name))
            {
                Name = path;
            }
        }
    }

    public class SidecarData
    {
        public bool IsFlagged { get; set; }
        public EditParameters Parameters { get; set; } = new();
    }

    public class CustomUserPreset
    {
        public string Name { get; set; } = "Mój Preset";
        public double Exposure { get; set; }
        public double Contrast { get; set; }
        public double Highlights { get; set; }
        public double Shadows { get; set; }
        public double Blacks { get; set; }
        public double Temperature { get; set; }
        public double Tint { get; set; }
        public double Vibrance { get; set; }
        public double Saturation { get; set; }
        public double SkinWarmth { get; set; }
        public double FoliageSat { get; set; }
        public double SkyBlueSat { get; set; }
        public double CurveShadows { get; set; }
        public double CurveMidtones { get; set; }
        public double CurveHighlights { get; set; }
        public double SepiaTone { get; set; }
        public double TealOrange { get; set; }
        public double CrossProcess { get; set; }
        public double FilmGrain { get; set; }
        public double MorningGlow { get; set; }
        public double Dehaze { get; set; }
        public double NoiseReduction { get; set; }
        public double SplitShadowHue { get; set; }
        public double SplitHighHue { get; set; }
        public double SplitStrength { get; set; }
        public double Clarity { get; set; }
        public double Sharpen { get; set; }
        public double Vignette { get; set; }
    }
}
