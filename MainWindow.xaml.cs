using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using FotoLabek.Models;
using FotoLabek.Helpers;

namespace FotoLabek
{
    public partial class MainWindow : Window
    {
        private readonly ObservableCollection<ImageItem> _currentImages = new();
        private readonly string[] _supportedExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".webp" };

        private ImageItem? _activeImageItem = null;
        private BitmapSource? _originalLoadedBitmap = null;
        private BitmapSource? _previewSourceBitmap = null;

        private int _currentRotation = 0;
        private bool _flipHorizontal = false;
        private bool _flipVertical = false;
        private string _watermarkLogoPath = string.Empty;
        private bool _isFullscreen = false;

        // Historia zmian (Undo / Redo)
        private readonly Stack<EditParameters> _undoStack = new();
        private readonly Stack<EditParameters> _redoStack = new();
        private EditParameters? _lastCommittedState = null;

        // Zoom & Pan
        private double _currentZoom = 1.0;
        private Point _panStartPoint;
        private bool _isPanning = false;

        // Kadrowanie (w tym interaktywne myszką)
        private bool _isCroppingActive = false;
        private bool _isInteractiveCropMode = false;
        private Rect _currentCropRectNorm = new Rect(0, 0, 1, 1);
        private Rect _draftCropRectNorm = new Rect(0.1, 0.1, 0.8, 0.8);
        private string _cropDragHandle = string.Empty; // "MOVE", "TL", "TR", "BL", "BR"
        private Point _cropDragStartPx;
        private Rect _cropDragStartNorm;

        // Pipeta balansu bieli & Retusz plamek & 3D LUT
        private bool _isWbPipetteActive = false;
        private bool _isSpotHealActive = false;
        private CubeLut3D? _activeLut = null;
        private string _activeLutPath = string.Empty;
        private List<SpotHealPoint> _currentHealSpots = new();

        // Interaktywna krzywa tonalna
        private int _draggingCurveNode = -1;

        // Kopiowanie/Wklejanie receptury
        private EditParameters? _copiedRecipe = null;

        // Własne presety użytkownika
        private readonly string _userPresetsFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FotoLabekPRO", "user_presets.json");
        private List<CustomUserPreset> _userPresets = new();

        private bool _isLightTheme = false;
        private readonly DispatcherTimer _renderDebounceTimer;
        private bool _isUpdatingSliders = true;
        private bool _isShowingRawOriginal = false;

        public MainWindow()
        {
            _renderDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(35)
            };
            _renderDebounceTimer.Tick += (s, e) =>
            {
                _renderDebounceTimer.Stop();
                PushUndoState();
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
            };

            _isUpdatingSliders = true;
            InitializeComponent();
            _isUpdatingSliders = false;

            FilmstripList.ItemsSource = _currentImages;

            Loaded += (s, e) =>
            {
                LoadDrivesAndFolders();
                LoadUserPresetsFromDisk();
                LoadPersistentAppSettings();
                ApplyLocalization();
            };
        }

        #region Drag & Drop (Pliki i Foldery)
        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] droppedPaths || droppedPaths.Length == 0) return;

            string first = droppedPaths[0];
            if (Directory.Exists(first))
            {
                LoadImagesFromFolder(first);
                TxtStatus.Text = $"📂 Wczytano upuszczony folder: {first}";
            }
            else if (File.Exists(first))
            {
                string? dir = System.IO.Path.GetDirectoryName(first);
                if (!string.IsNullOrEmpty(dir))
                {
                    LoadImagesFromFolder(dir);
                    var target = _currentImages.FirstOrDefault(x => string.Equals(x.FilePath, first, StringComparison.OrdinalIgnoreCase));
                    if (target != null)
                    {
                        FilmstripList.SelectedItem = target;
                        FilmstripList.ScrollIntoView(target);
                    }
                    TxtStatus.Text = $"🖼️ Otwarto upuszczony plik: {System.IO.Path.GetFileName(first)}";
                }
            }
        }
        #endregion

        #region Pamięć ustawień per zdjęcie (Pliki .labek Sidecar)
        private static string GetSidecarPath(string imagePath) => imagePath + ".labek";

        private void SaveSidecarForCurrentPhoto()
        {
            if (_activeImageItem == null || ChkAutoSidecar?.IsChecked != true) return;
            try
            {
                var p = GetCurrentParameters();
                p.IsSplitCompare = false;
                p.ShowClipping = false;

                bool modified = p.HasAnyModification() || _activeImageItem.IsFlagged;
                _activeImageItem.HasEdits = p.HasAnyModification();

                string sidecarPath = GetSidecarPath(_activeImageItem.FilePath);
                if (!modified)
                {
                    if (File.Exists(sidecarPath)) File.Delete(sidecarPath);
                    return;
                }

                var data = new SidecarData
                {
                    IsFlagged = _activeImageItem.IsFlagged,
                    Parameters = p
                };
                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(sidecarPath, json);
            }
            catch { }
        }

        private SidecarData? TryLoadSidecar(string imagePath)
        {
            try
            {
                string sidecarPath = GetSidecarPath(imagePath);
                if (File.Exists(sidecarPath))
                {
                    string json = File.ReadAllText(sidecarPath);
                    return JsonSerializer.Deserialize<SidecarData>(json);
                }
            }
            catch { }
            return null;
        }
        #endregion

        #region Skróty klawiszowe (Spacja, J, P, F11, Ctrl+C/V/S/Z/Y, Strzałki)
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;

            if (e.Key == Key.Space && !_isShowingRawOriginal)
            {
                _isShowingRawOriginal = true;
                RenderLivePreview();
                TxtStatus.Text = "Podgląd oryginału [Spacja]...";
                e.Handled = true;
            }
            else if (e.Key == Key.J)
            {
                if (BtnClipping != null) BtnClipping.IsChecked = !(BtnClipping.IsChecked == true);
                e.Handled = true;
            }
            else if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                CopyRecipe_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                PasteRecipe_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                Export_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Z && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                Undo_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Y && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                Redo_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.F11)
            {
                ToggleFullscreen_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.P)
            {
                ToggleFlag_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Right && FilmstripList.Items.Count > 0)
            {
                if (FilmstripList.SelectedIndex < FilmstripList.Items.Count - 1)
                    FilmstripList.SelectedIndex++;
                e.Handled = true;
            }
            else if (e.Key == Key.Left && FilmstripList.Items.Count > 0)
            {
                if (FilmstripList.SelectedIndex > 0)
                    FilmstripList.SelectedIndex--;
                e.Handled = true;
            }
        }

        private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && _isShowingRawOriginal)
            {
                _isShowingRawOriginal = false;
                RenderLivePreview();
                TxtStatus.Text = "Powrót do wersji wyedytowanej";
                e.Handled = true;
            }
        }
        #endregion

        #region Pipeta WB, Przepały (J), Tryby, Undo/Redo, F11, Flagi, Odbicia, Logo PNG
        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveSidecarForCurrentPhoto();
            SavePersistentAppSettings();
        }

        private void LoadPersistentAppSettings()
        {
            var s = AppSettingsManager.Load();
            _isUpdatingSliders = true;
            if (!string.IsNullOrWhiteSpace(s.Language) && ComboLang != null)
            {
                for (int i = 0; i < ComboLang.Items.Count; i++)
                {
                    if (ComboLang.Items[i] is ComboBoxItem cbi && string.Equals(cbi.Content?.ToString(), s.Language, StringComparison.OrdinalIgnoreCase))
                    {
                        ComboLang.SelectedIndex = i;
                        LocalizationManager.CurrentLanguage = s.Language;
                        break;
                    }
                }
            }
            if (TxtWatermarkText != null && !string.IsNullOrWhiteSpace(s.WatermarkText)) TxtWatermarkText.Text = s.WatermarkText;
            if (!string.IsNullOrWhiteSpace(s.WatermarkLogoPath) && File.Exists(s.WatermarkLogoPath))
            {
                _watermarkLogoPath = s.WatermarkLogoPath;
                if (TxtLogoPath != null) TxtLogoPath.Text = $"Logo: {System.IO.Path.GetFileName(_watermarkLogoPath)}";
            }
            if (SliderWatermarkOp != null) SliderWatermarkOp.Value = Math.Clamp(s.WatermarkOpacity, 0.1, 1.0);
            if (ComboWatermarkPos != null && s.WatermarkPosition >= 0 && s.WatermarkPosition < ComboWatermarkPos.Items.Count) ComboWatermarkPos.SelectedIndex = s.WatermarkPosition;
            if (ChkEmbedProfile != null) ChkEmbedProfile.IsChecked = s.EmbedSRGB;
            if (ChkStripMetadata != null) ChkStripMetadata.IsChecked = s.StripMetadataOnExport;
            if (ComboExportSize != null && s.ExportSizeIndex >= 0 && s.ExportSizeIndex < ComboExportSize.Items.Count) ComboExportSize.SelectedIndex = s.ExportSizeIndex;
            if (SliderJpegQ != null) SliderJpegQ.Value = Math.Clamp(s.JpegQuality, 50, 100);
            if (ChkAutoSidecar != null) ChkAutoSidecar.IsChecked = s.AutoSidecar;
            _isUpdatingSliders = false;

            if (s.IsLightTheme && !_isLightTheme)
            {
                ToggleTheme_Click(this, new RoutedEventArgs());
            }

            if (!string.IsNullOrWhiteSpace(s.LastFolder) && Directory.Exists(s.LastFolder))
            {
                LoadImagesFromFolder(s.LastFolder);
            }
        }

        private void SavePersistentAppSettings()
        {
            var s = new AppSettings
            {
                Language = LocalizationManager.CurrentLanguage,
                IsLightTheme = _isLightTheme,
                LastFolder = Directory.Exists(TxtCurrentPath?.Text) ? TxtCurrentPath.Text : string.Empty,
                WatermarkText = TxtWatermarkText?.Text ?? "© OGŚ Photography",
                WatermarkLogoPath = _watermarkLogoPath,
                WatermarkOpacity = SliderWatermarkOp?.Value ?? 0.65,
                WatermarkPosition = ComboWatermarkPos?.SelectedIndex ?? 0,
                EmbedSRGB = ChkEmbedProfile?.IsChecked ?? true,
                StripMetadataOnExport = ChkStripMetadata?.IsChecked ?? true,
                ExportSizeIndex = ComboExportSize?.SelectedIndex ?? 0,
                JpegQuality = SliderJpegQ?.Value ?? 95.0,
                AutoSidecar = ChkAutoSidecar?.IsChecked ?? true
            };
            AppSettingsManager.Save(s);
        }

        private void SpotHeal_Toggle(object sender, RoutedEventArgs e)
        {
            _isSpotHealActive = BtnSpotHeal?.IsChecked == true;
            if (_isSpotHealActive && BtnWbPipette != null) BtnWbPipette.IsChecked = false;
            ImageScrollViewer.Cursor = _isSpotHealActive ? Cursors.Cross : Cursors.Hand;
            TxtStatus.Text = _isSpotHealActive
                ? "🩹 Retusz plamek aktywny: kliknij na plamkę/paproch na zdjęciu, aby go usunąć"
                : "Retusz plamek wyłączony";
        }

        private void ClearHealSpots_Click(object sender, RoutedEventArgs e)
        {
            if (_currentHealSpots.Count == 0) return;
            PushUndoState();
            _currentHealSpots.Clear();
            if (TxtSpotCount != null) TxtSpotCount.Text = "Plamki: 0";
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "Wyczyszczono wszystkie punkty retuszu plamek.";
        }

        private void LoadCubeLut_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Wybierz plik 3D LUT (.cube)",
                Filter = "Pliki 3D LUT (*.cube)|*.cube|Wszystkie pliki (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                var lut = CubeLut3D.LoadFromFile(dlg.FileName);
                if (lut == null)
                {
                    MessageBox.Show("Nie udało się wczytać pliku .cube lub plik nie spełnia wymogów Tarczy OGŚ.", "3D LUT", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                PushUndoState();
                _activeLut = lut;
                _activeLutPath = dlg.FileName;
                if (TxtLutName != null) TxtLutName.Text = $"LUT: {lut.Name} ({lut.Size}³)";
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
                TxtStatus.Text = $"🎞️ Załadowano 3D LUT: {lut.Name}";
            }
        }

        private void ClearCubeLut_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _activeLut = null;
            _activeLutPath = string.Empty;
            if (TxtLutName != null) TxtLutName.Text = "Brak aktywnego profilu 3D LUT";
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "Usunięto aktywny profil 3D LUT.";
        }

        private void WbPipette_Toggle(object sender, RoutedEventArgs e)
        {
            _isWbPipetteActive = BtnWbPipette?.IsChecked == true;
            ImageScrollViewer.Cursor = _isWbPipetteActive ? Cursors.Cross : Cursors.Hand;
            TxtStatus.Text = _isWbPipetteActive
                ? "💧 Pipeta WB aktywna: kliknij w biały lub szary punkt na zdjęciu"
                : "Pipeta WB wyłączona";
        }

        private void MainImageDisplay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_previewSourceBitmap == null || MainImageDisplay.ActualWidth <= 0 || MainImageDisplay.ActualHeight <= 0)
                return;

            if (_isSpotHealActive)
            {
                Point pt = e.GetPosition(MainImageDisplay);
                double nx = Math.Clamp(pt.X / MainImageDisplay.ActualWidth, 0.0, 1.0);
                double ny = Math.Clamp(pt.Y / MainImageDisplay.ActualHeight, 0.0, 1.0);
                double radNorm = (SliderSpotRad?.Value ?? 1.5) / 100.0;

                PushUndoState();
                _currentHealSpots.Add(new SpotHealPoint { NormX = nx, NormY = ny, RadiusNorm = radNorm });
                if (TxtSpotCount != null) TxtSpotCount.Text = $"Plamki: {_currentHealSpots.Count}";
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
                TxtStatus.Text = $"🩹 Usunięto plamkę #{_currentHealSpots.Count}";
                e.Handled = true;
                return;
            }

            if (!_isWbPipetteActive) return;

            Point clickPt = e.GetPosition(MainImageDisplay);
            double normX = Math.Clamp(clickPt.X / MainImageDisplay.ActualWidth, 0.0, 1.0);
            double normY = Math.Clamp(clickPt.Y / MainImageDisplay.ActualHeight, 0.0, 1.0);

            var (temp, tint) = ImageProcessor.CalculateWhiteBalanceFromPoint(_previewSourceBitmap, normX, normY);
            PushUndoState();
            _isUpdatingSliders = true;
            SliderTemp.Value = temp;
            SliderTint.Value = tint;
            if (TxtValTemp != null) TxtValTemp.Text = ((int)temp).ToString();
            if (TxtValTint != null) TxtValTint.Text = ((int)tint).ToString();
            _isUpdatingSliders = false;

            if (BtnWbPipette != null) BtnWbPipette.IsChecked = false;
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = $"💧 Balans bieli z pipety: Temperatura {temp:+0;-0}, Tinta {tint:+0;-0}";
            e.Handled = true;
        }

        private void Clipping_Toggle(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSliders) return;
            RenderLivePreview();
            TxtStatus.Text = BtnClipping?.IsChecked == true
                ? "⚠️ Ostrzeganie o przepałach WŁ. (Czerwony = przepał bieli, Niebieski = smolista czerń)"
                : "Ostrzeganie o przepałach WYŁ.";
        }

        private void TabMode_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSliders || LeftPanelCol == null || RightPanelCol == null || FilmstripRow == null) return;
            if (TabPhotoLib?.IsChecked == true)
            {
                LeftPanelCol.Width = new GridLength(280);
                RightPanelCol.Width = new GridLength(0);
                FilmstripRow.Height = new GridLength(220);
                TxtStatus.Text = "Tryb Biblioteka – powiększona przeglądarka katalogów i miniatur";
            }
            else
            {
                LeftPanelCol.Width = new GridLength(250);
                RightPanelCol.Width = new GridLength(395);
                FilmstripRow.Height = new GridLength(142);
                TxtStatus.Text = "Tryb Korekcja – pełna pracownia edycji";
            }
        }

        private void ToggleFullscreen_Click(object sender, RoutedEventArgs e)
        {
            _isFullscreen = !_isFullscreen;
            if (_isFullscreen)
            {
                LeftPanelCol.Width = new GridLength(0);
                RightPanelCol.Width = new GridLength(0);
                FilmstripRow.Height = new GridLength(0);
                TxtStatus.Text = "Podgląd pełnoekranowy (naciśnij F11, aby wrócić)";
            }
            else
            {
                LeftPanelCol.Width = new GridLength(250);
                RightPanelCol.Width = new GridLength(395);
                FilmstripRow.Height = new GridLength(142);
                TxtStatus.Text = "Przywrócono panele boczne";
            }
            ApplyZoomFit();
        }

        private void ToggleFlag_Click(object sender, RoutedEventArgs e)
        {
            if (FilmstripList.SelectedItem is ImageItem item)
            {
                item.IsFlagged = !item.IsFlagged;
                SaveSidecarForCurrentPhoto();
                int flaggedCount = _currentImages.Count(x => x.IsFlagged);
                TxtStatus.Text = item.IsFlagged
                    ? $"★ Oznaczono zdjęcie: {item.FileName} (łącznie oznaczonych: {flaggedCount})"
                    : $"Odznaczono zdjęcie: {item.FileName} (łącznie oznaczonych: {flaggedCount})";
            }
        }

        private void PushUndoState()
        {
            if (_lastCommittedState != null)
            {
                _undoStack.Push(_lastCommittedState.Clone());
                if (_undoStack.Count > 40)
                {
                    var trimmed = _undoStack.Take(40).Reverse().ToList();
                    _undoStack.Clear();
                    foreach (var st in trimmed) _undoStack.Push(st);
                }
                _redoStack.Clear();
            }
            _lastCommittedState = GetCurrentParameters().Clone();
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (_undoStack.Count == 0)
            {
                TxtStatus.Text = "Brak kroków do cofnięcia.";
                return;
            }
            _redoStack.Push(GetCurrentParameters().Clone());
            var prev = _undoStack.Pop();
            _lastCommittedState = prev.Clone();
            ApplyParametersToSliders(prev);
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = $"↩ Cofnięto zmianę (pozostało w historii: {_undoStack.Count})";
        }

        private void Redo_Click(object sender, RoutedEventArgs e)
        {
            if (_redoStack.Count == 0)
            {
                TxtStatus.Text = "Brak kroków do ponowienia.";
                return;
            }
            _undoStack.Push(GetCurrentParameters().Clone());
            var next = _redoStack.Pop();
            _lastCommittedState = next.Clone();
            ApplyParametersToSliders(next);
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "↪ Ponowiono zmianę";
        }

        private void FlipH_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _flipHorizontal = !_flipHorizontal;
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = _flipHorizontal ? "Odbicie lustrzane w poziomie: WŁ." : "Odbicie lustrzane w poziomie: WYŁ.";
        }

        private void FlipV_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _flipVertical = !_flipVertical;
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = _flipVertical ? "Odbicie lustrzane w pionie: WŁ." : "Odbicie lustrzane w pionie: WYŁ.";
        }

        private void SelectWatermarkLogo_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Wybierz plik graficzny logo (PNG z przezroczystością)",
                Filter = "Obrazy PNG (*.png)|*.png|Wszystkie obrazy (*.png;*.jpg)|*.png;*.jpg"
            };
            if (dlg.ShowDialog() == true)
            {
                _watermarkLogoPath = dlg.FileName;
                if (TxtLogoPath != null) TxtLogoPath.Text = $"Logo: {System.IO.Path.GetFileName(_watermarkLogoPath)}";
                if (ChkWatermark != null) ChkWatermark.IsChecked = true;
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
                TxtStatus.Text = $"Wczytano graficzny znak wodny: {System.IO.Path.GetFileName(_watermarkLogoPath)}";
            }
        }

        private void ClearWatermarkLogo_Click(object sender, RoutedEventArgs e)
        {
            _watermarkLogoPath = string.Empty;
            if (TxtLogoPath != null) TxtLogoPath.Text = "Tryb: Znak tekstowy";
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "Usunięto logo PNG – powrót do znaku tekstowego.";
        }
        #endregion

        #region Interaktywne Kadrowanie Myszką (Rule of Thirds Overlay)
        private void InteractiveCrop_Toggle(object sender, RoutedEventArgs e)
        {
            _isInteractiveCropMode = BtnInteractiveCrop?.IsChecked == true;
            if (_isInteractiveCropMode)
            {
                if (_previewSourceBitmap == null)
                {
                    if (BtnInteractiveCrop != null) BtnInteractiveCrop.IsChecked = false;
                    return;
                }
                // Pokaż pełny kadr pod nakładką, żeby można było swobodnie dopasować ramkę
                _isCroppingActive = false;
                RenderLivePreview();
                _draftCropRectNorm = _currentCropRectNorm.Width < 0.99 || _currentCropRectNorm.Height < 0.99
                    ? _currentCropRectNorm
                    : new Rect(0.1, 0.1, 0.8, 0.8);
                CropOverlayCanvas.Visibility = Visibility.Visible;
                DrawCropOverlay();
                TxtStatus.Text = "📐 Przeciągnij narożniki lub środek ramki, a następnie kliknij '✂️ Zastosuj kadr'";
            }
            else
            {
                CropOverlayCanvas.Visibility = Visibility.Collapsed;
            }
        }

        private void ComboCropRatio_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingSliders || !_isInteractiveCropMode || _previewSourceBitmap == null) return;
            AdjustDraftCropToSelectedAspect();
            DrawCropOverlay();
        }

        private void AdjustDraftCropToSelectedAspect()
        {
            if (_previewSourceBitmap == null) return;
            double targetAspect = GetSelectedCropAspect();
            if (targetAspect <= 0) return;

            double srcAspect = (double)_previewSourceBitmap.PixelWidth / _previewSourceBitmap.PixelHeight;
            if (srcAspect > targetAspect)
            {
                double wNorm = Math.Min(0.9, (targetAspect / srcAspect) * 0.9);
                _draftCropRectNorm = new Rect((1.0 - wNorm) / 2.0, 0.05, wNorm, 0.9);
            }
            else
            {
                double hNorm = Math.Min(0.9, (srcAspect / targetAspect) * 0.9);
                _draftCropRectNorm = new Rect(0.05, (1.0 - hNorm) / 2.0, 0.9, hNorm);
            }
        }

        private double GetSelectedCropAspect()
        {
            int idx = ComboCropRatio?.SelectedIndex ?? 0;
            return idx switch
            {
                1 => 1.0,
                2 => 16.0 / 9.0,
                3 => 4.0 / 3.0,
                4 => 3.0 / 2.0,
                _ => 0.0
            };
        }

        private void DrawCropOverlay()
        {
            if (CropOverlayCanvas == null || MainImageDisplay.Source is not BitmapSource bmp) return;
            double imgW = bmp.PixelWidth;
            double imgH = bmp.PixelHeight;
            CropOverlayCanvas.Width = imgW;
            CropOverlayCanvas.Height = imgH;
            CropOverlayCanvas.Children.Clear();

            double rx = _draftCropRectNorm.X * imgW;
            double ry = _draftCropRectNorm.Y * imgH;
            double rw = _draftCropRectNorm.Width * imgW;
            double rh = _draftCropRectNorm.Height * imgH;

            // Przyciemnione tło poza kadrem (4 prostokąty)
            var dimBrush = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0));
            AddRect(0, 0, imgW, ry, dimBrush);
            AddRect(0, ry + rh, imgW, Math.Max(0, imgH - (ry + rh)), dimBrush);
            AddRect(0, ry, rx, rh, dimBrush);
            AddRect(rx + rw, ry, Math.Max(0, imgW - (rx + rw)), rh, dimBrush);

            // Główna ramka kadru
            double strokeT = Math.Max(2.0, imgW / 450.0);
            var borderRect = new Rectangle
            {
                Width = rw,
                Height = rh,
                Stroke = Brushes.White,
                StrokeThickness = strokeT
            };
            Canvas.SetLeft(borderRect, rx);
            Canvas.SetTop(borderRect, ry);
            CropOverlayCanvas.Children.Add(borderRect);

            // Siatka trójpodziału (Rule of Thirds)
            var gridBrush = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
            for (int k = 1; k <= 2; k++)
            {
                CropOverlayCanvas.Children.Add(new Line { X1 = rx + rw * k / 3.0, Y1 = ry, X2 = rx + rw * k / 3.0, Y2 = ry + rh, Stroke = gridBrush, StrokeThickness = strokeT * 0.6 });
                CropOverlayCanvas.Children.Add(new Line { X1 = rx, Y1 = ry + rh * k / 3.0, X2 = rx + rw, Y2 = ry + rh * k / 3.0, Stroke = gridBrush, StrokeThickness = strokeT * 0.6 });
            }

            // 4 uchwyty w narożnikach
            double hSize = Math.Max(14.0, imgW / 70.0);
            DrawCropCorner(rx, ry, hSize);
            DrawCropCorner(rx + rw, ry, hSize);
            DrawCropCorner(rx, ry + rh, hSize);
            DrawCropCorner(rx + rw, ry + rh, hSize);
        }

        private void AddRect(double x, double y, double w, double h, Brush fill)
        {
            if (w <= 0 || h <= 0) return;
            var r = new Rectangle { Width = w, Height = h, Fill = fill };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            CropOverlayCanvas.Children.Add(r);
        }

        private void DrawCropCorner(double cx, double cy, double size)
        {
            var r = new Rectangle { Width = size, Height = size, Fill = Brushes.DeepSkyBlue, Stroke = Brushes.White, StrokeThickness = 1.5 };
            Canvas.SetLeft(r, cx - size / 2.0);
            Canvas.SetTop(r, cy - size / 2.0);
            CropOverlayCanvas.Children.Add(r);
        }

        private void CropOverlay_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_isInteractiveCropMode || MainImageDisplay.Source is not BitmapSource bmp) return;
            Point pos = e.GetPosition(CropOverlayCanvas);
            double imgW = bmp.PixelWidth;
            double imgH = bmp.PixelHeight;
            double tol = Math.Max(24.0, imgW / 32.0);

            double rx = _draftCropRectNorm.X * imgW;
            double ry = _draftCropRectNorm.Y * imgH;
            double rw = _draftCropRectNorm.Width * imgW;
            double rh = _draftCropRectNorm.Height * imgH;

            if ((pos - new Point(rx, ry)).Length < tol) _cropDragHandle = "TL";
            else if ((pos - new Point(rx + rw, ry)).Length < tol) _cropDragHandle = "TR";
            else if ((pos - new Point(rx, ry + rh)).Length < tol) _cropDragHandle = "BL";
            else if ((pos - new Point(rx + rw, ry + rh)).Length < tol) _cropDragHandle = "BR";
            else if (pos.X >= rx && pos.X <= rx + rw && pos.Y >= ry && pos.Y <= ry + rh) _cropDragHandle = "MOVE";
            else _cropDragHandle = string.Empty;

            if (!string.IsNullOrEmpty(_cropDragHandle))
            {
                _cropDragStartPx = pos;
                _cropDragStartNorm = _draftCropRectNorm;
                CropOverlayCanvas.CaptureMouse();
                e.Handled = true;
            }
        }

        private void CropOverlay_MouseMove(object sender, MouseEventArgs e)
        {
            if (string.IsNullOrEmpty(_cropDragHandle) || MainImageDisplay.Source is not BitmapSource bmp) return;
            Point pos = e.GetPosition(CropOverlayCanvas);
            double dx = (pos.X - _cropDragStartPx.X) / bmp.PixelWidth;
            double dy = (pos.Y - _cropDragStartPx.Y) / bmp.PixelHeight;

            double x = _cropDragStartNorm.X;
            double y = _cropDragStartNorm.Y;
            double w = _cropDragStartNorm.Width;
            double h = _cropDragStartNorm.Height;
            const double minSize = 0.08;

            if (_cropDragHandle == "MOVE")
            {
                x = Math.Clamp(x + dx, 0.0, 1.0 - w);
                y = Math.Clamp(y + dy, 0.0, 1.0 - h);
            }
            else if (_cropDragHandle == "TL")
            {
                double nx = Math.Clamp(x + dx, 0.0, x + w - minSize);
                double ny = Math.Clamp(y + dy, 0.0, y + h - minSize);
                w = (x + w) - nx;
                h = (y + h) - ny;
                x = nx; y = ny;
            }
            else if (_cropDragHandle == "TR")
            {
                double ny = Math.Clamp(y + dy, 0.0, y + h - minSize);
                w = Math.Clamp(w + dx, minSize, 1.0 - x);
                h = (y + h) - ny;
                y = ny;
            }
            else if (_cropDragHandle == "BL")
            {
                double nx = Math.Clamp(x + dx, 0.0, x + w - minSize);
                w = (x + w) - nx;
                h = Math.Clamp(h + dy, minSize, 1.0 - y);
                x = nx;
            }
            else if (_cropDragHandle == "BR")
            {
                w = Math.Clamp(w + dx, minSize, 1.0 - x);
                h = Math.Clamp(h + dy, minSize, 1.0 - y);
            }

            _draftCropRectNorm = new Rect(x, y, w, h);
            DrawCropOverlay();
            e.Handled = true;
        }

        private void CropOverlay_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!string.IsNullOrEmpty(_cropDragHandle))
            {
                _cropDragHandle = string.Empty;
                CropOverlayCanvas.ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private void ApplyCrop_Click(object sender, RoutedEventArgs e)
        {
            if (_originalLoadedBitmap == null) return;
            PushUndoState();

            if (_isInteractiveCropMode)
            {
                _currentCropRectNorm = _draftCropRectNorm;
                _isInteractiveCropMode = false;
                if (BtnInteractiveCrop != null) BtnInteractiveCrop.IsChecked = false;
                CropOverlayCanvas.Visibility = Visibility.Collapsed;
            }
            else
            {
                double targetAspect = GetSelectedCropAspect();
                if (targetAspect > 0)
                {
                    double srcAspect = (double)_originalLoadedBitmap.PixelWidth / _originalLoadedBitmap.PixelHeight;
                    if (srcAspect > targetAspect)
                    {
                        double wNorm = targetAspect / srcAspect;
                        _currentCropRectNorm = new Rect((1.0 - wNorm) / 2.0, 0.05, wNorm, 0.90);
                    }
                    else
                    {
                        double hNorm = srcAspect / targetAspect;
                        _currentCropRectNorm = new Rect(0.05, (1.0 - hNorm) / 2.0, 0.90, hNorm);
                    }
                }
                else
                {
                    _currentCropRectNorm = new Rect(0.1, 0.1, 0.8, 0.8);
                }
            }

            _isCroppingActive = true;
            RenderLivePreview();
            ApplyZoomFit();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "✂️ Zastosowano kadr.";
        }

        private void ResetCrop_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _isCroppingActive = false;
            _isInteractiveCropMode = false;
            if (BtnInteractiveCrop != null) BtnInteractiveCrop.IsChecked = false;
            CropOverlayCanvas.Visibility = Visibility.Collapsed;
            _currentCropRectNorm = new Rect(0, 0, 1, 1);
            RenderLivePreview();
            ApplyZoomFit();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "Cofnięto kadrowanie do pełnego obrazu.";
        }
        #endregion

        #region Motyw Ciemny / Jasny (Theme Switch)
        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _isLightTheme = !_isLightTheme;
            if (_isLightTheme)
            {
                Resources["PanelBg"] = new SolidColorBrush(Color.FromRgb(242, 244, 247));
                Resources["BorderDark"] = new SolidColorBrush(Color.FromRgb(208, 213, 221));
                Resources["TextDim"] = new SolidColorBrush(Color.FromRgb(71, 84, 103));
                Background = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                Foreground = new SolidColorBrush(Color.FromRgb(29, 41, 57));
                TxtStatus.Text = "Przełączono na motyw jasny (Light Studio)";
            }
            else
            {
                Resources["PanelBg"] = new SolidColorBrush(Color.FromRgb(32, 32, 32));
                Resources["BorderDark"] = new SolidColorBrush(Color.FromRgb(48, 48, 48));
                Resources["TextDim"] = new SolidColorBrush(Color.FromRgb(142, 142, 142));
                Background = new SolidColorBrush(Color.FromRgb(24, 24, 24));
                Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 220));
                TxtStatus.Text = "Przełączono na motyw ciemny (Dark Darkroom)";
            }
        }
        #endregion

        #region Kopiowanie / Wklejanie Ustawień oraz Własne Presety Użytkownika
        private void CopyRecipe_Click(object sender, RoutedEventArgs e)
        {
            _copiedRecipe = GetCurrentParameters().Clone();
            TxtStatus.Text = "📋 Skopiowano ustawienia korekcji (Recipe) do schowka programu!";
        }

        private void PasteRecipe_Click(object sender, RoutedEventArgs e)
        {
            if (_copiedRecipe == null)
            {
                TxtStatus.Text = "Brak skopiowanych ustawień do wklejenia.";
                return;
            }

            PushUndoState();
            ApplyParametersToSliders(_copiedRecipe);
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "📥 Wklejono ustawienia korekcji na aktywne zdjęcie!";
        }

        private void ApplyParametersToSliders(EditParameters p)
        {
            _isUpdatingSliders = true;
            if (SliderExp != null) SliderExp.Value = p.Exposure;
            if (SliderContrast != null) SliderContrast.Value = p.Contrast;
            if (SliderHighlights != null) SliderHighlights.Value = p.Highlights;
            if (SliderShadows != null) SliderShadows.Value = p.Shadows;
            if (SliderBlacks != null) SliderBlacks.Value = p.Blacks;
            if (SliderTemp != null) SliderTemp.Value = p.Temperature;
            if (SliderTint != null) SliderTint.Value = p.Tint;
            if (SliderVibrance != null) SliderVibrance.Value = p.Vibrance;
            if (SliderSat != null) SliderSat.Value = p.Saturation;
            if (SliderSkin != null) SliderSkin.Value = p.SkinWarmth;
            if (SliderFoliage != null) SliderFoliage.Value = p.FoliageSat;
            if (SliderSky != null) SliderSky.Value = p.SkyBlueSat;
            if (SliderCurveS != null) SliderCurveS.Value = p.CurveShadows;
            if (SliderCurveM != null) SliderCurveM.Value = p.CurveMidtones;
            if (SliderCurveH != null) SliderCurveH.Value = p.CurveHighlights;
            if (SliderSepia != null) SliderSepia.Value = p.SepiaTone;
            if (SliderTealOrange != null) SliderTealOrange.Value = p.TealOrange;
            if (SliderCross != null) SliderCross.Value = p.CrossProcess;
            if (SliderGrain != null) SliderGrain.Value = p.FilmGrain;
            if (SliderGlow != null) SliderGlow.Value = p.MorningGlow;
            if (SliderDehaze != null) SliderDehaze.Value = p.Dehaze;
            if (SliderLutStr != null) SliderLutStr.Value = p.LutStrength;
            _activeLutPath = p.LutFilePath ?? string.Empty;
            _activeLut = !string.IsNullOrWhiteSpace(_activeLutPath) && File.Exists(_activeLutPath) ? CubeLut3D.LoadFromFile(_activeLutPath) : null;
            if (TxtLutName != null) TxtLutName.Text = _activeLut != null ? $"LUT: {_activeLut.Name} ({_activeLut.Size}³)" : "Brak aktywnego profilu 3D LUT";
            _currentHealSpots = p.HealSpots != null ? p.HealSpots.Select(s => new SpotHealPoint { NormX = s.NormX, NormY = s.NormY, RadiusNorm = s.RadiusNorm }).ToList() : new();
            if (TxtSpotCount != null) TxtSpotCount.Text = $"Plamki: {_currentHealSpots.Count}";
            if (SliderNoise != null) SliderNoise.Value = p.NoiseReduction;
            if (SliderSplitStr != null) SliderSplitStr.Value = p.SplitStrength;
            if (SliderSplitSh != null) SliderSplitSh.Value = p.SplitShadowHue;
            if (SliderSplitHi != null) SliderSplitHi.Value = p.SplitHighHue;
            if (SliderGradExp != null) SliderGradExp.Value = p.GradExposure;
            if (SliderGradTemp != null) SliderGradTemp.Value = p.GradTemp;
            if (SliderGradPos != null) SliderGradPos.Value = p.GradPosition;
            if (SliderGradFeather != null) SliderGradFeather.Value = p.GradFeather;
            if (SliderRadExp != null) SliderRadExp.Value = p.RadialExposure;
            if (SliderRadRadius != null) SliderRadRadius.Value = p.RadialRadius;
            if (SliderPersp != null) SliderPersp.Value = p.PerspectiveVertical;
            if (SliderStraighten != null) SliderStraighten.Value = p.StraightenAngle;
            if (SliderClarity != null) SliderClarity.Value = p.Clarity;
            if (SliderSharp != null) SliderSharp.Value = p.Sharpen;
            if (SliderVignette != null) SliderVignette.Value = p.Vignette;
            if (ChkFrame != null) ChkFrame.IsChecked = p.EnableFrame;
            if (SliderFrameW != null) SliderFrameW.Value = p.FrameWidthPercent;
            if (ComboFrameColor != null) ComboFrameColor.SelectedIndex = p.FrameColorIndex;
            if (ChkWatermark != null) ChkWatermark.IsChecked = p.EnableWatermark;
            if (TxtWatermarkText != null && !string.IsNullOrEmpty(p.WatermarkText)) TxtWatermarkText.Text = p.WatermarkText;
            if (SliderWatermarkOp != null) SliderWatermarkOp.Value = p.WatermarkOpacity;
            if (ComboWatermarkPos != null) ComboWatermarkPos.SelectedIndex = p.WatermarkPosition;
            _watermarkLogoPath = p.WatermarkLogoPath ?? string.Empty;
            if (TxtLogoPath != null) TxtLogoPath.Text = string.IsNullOrEmpty(_watermarkLogoPath) ? "Tryb: Znak tekstowy" : $"Logo: {System.IO.Path.GetFileName(_watermarkLogoPath)}";
            _currentRotation = p.Rotation;
            _flipHorizontal = p.FlipHorizontal;
            _flipVertical = p.FlipVertical;
            _isCroppingActive = p.IsCropped;
            _currentCropRectNorm = p.CropRectNorm.Width > 0.05 ? p.CropRectNorm : new Rect(0, 0, 1, 1);
            _isUpdatingSliders = false;
            RefreshSliderValueLabels();
        }

        private void SaveUserPreset_Click(object sender, RoutedEventArgs e)
        {
            string defaultName = $"Mój Styl #{_userPresets.Count + 1}";
            string? presetName = PromptForPresetName(defaultName);
            if (string.IsNullOrWhiteSpace(presetName)) return;
            var p = GetCurrentParameters();

            var custom = new CustomUserPreset
            {
                Name = presetName,
                Exposure = p.Exposure,
                Contrast = p.Contrast,
                Highlights = p.Highlights,
                Shadows = p.Shadows,
                Blacks = p.Blacks,
                Temperature = p.Temperature,
                Tint = p.Tint,
                Vibrance = p.Vibrance,
                Saturation = p.Saturation,
                SkinWarmth = p.SkinWarmth,
                FoliageSat = p.FoliageSat,
                SkyBlueSat = p.SkyBlueSat,
                CurveShadows = p.CurveShadows,
                CurveMidtones = p.CurveMidtones,
                CurveHighlights = p.CurveHighlights,
                SepiaTone = p.SepiaTone,
                TealOrange = p.TealOrange,
                CrossProcess = p.CrossProcess,
                FilmGrain = p.FilmGrain,
                MorningGlow = p.MorningGlow,
                Dehaze = p.Dehaze,
                NoiseReduction = p.NoiseReduction,
                SplitShadowHue = p.SplitShadowHue,
                SplitHighHue = p.SplitHighHue,
                SplitStrength = p.SplitStrength,
                Clarity = p.Clarity,
                Sharpen = p.Sharpen,
                Vignette = p.Vignette
            };

            _userPresets.Add(custom);
            SaveUserPresetsToDisk();
            RefreshUserPresetsUI();
            TxtStatus.Text = $"⭐ Zapisano własny preset: {presetName}";
        }

        private string? PromptForPresetName(string defaultName)
        {
            var dlg = new Window
            {
                Title = "Zapisz własny preset",
                Width = 340,
                Height = 145,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                Foreground = Brushes.White
            };
            var sp = new StackPanel { Margin = new Thickness(14) };
            sp.Children.Add(new TextBlock { Text = "Podaj nazwę dla własnego presetu:", Margin = new Thickness(0, 0, 0, 8), Foreground = Brushes.LightGray });
            var tb = new TextBox { Text = defaultName, Background = new SolidColorBrush(Color.FromRgb(45, 45, 45)), Foreground = Brushes.White, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0, 0, 0, 12) };
            tb.SelectAll();
            sp.Children.Add(tb);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var okBtn = new Button { Content = "Zapisz", Width = 75, IsDefault = true, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(4) };
            var cancelBtn = new Button { Content = "Anuluj", Width = 75, IsCancel = true, Padding = new Thickness(4) };
            okBtn.Click += (s, e) => { dlg.DialogResult = true; dlg.Close(); };
            btnPanel.Children.Add(okBtn);
            btnPanel.Children.Add(cancelBtn);
            sp.Children.Add(btnPanel);
            dlg.Content = sp;

            return dlg.ShowDialog() == true ? tb.Text.Trim() : null;
        }

        private void LoadUserPresetsFromDisk()
        {
            try
            {
                if (File.Exists(_userPresetsFile))
                {
                    string json = File.ReadAllText(_userPresetsFile);
                    var loaded = JsonSerializer.Deserialize<List<CustomUserPreset>>(json);
                    if (loaded != null) _userPresets = loaded;
                }
            }
            catch { }
            RefreshUserPresetsUI();
        }

        private void SaveUserPresetsToDisk()
        {
            try
            {
                string? dir = System.IO.Path.GetDirectoryName(_userPresetsFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(_userPresets, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_userPresetsFile, json);
            }
            catch { }
        }

        private void RefreshUserPresetsUI()
        {
            if (UserPresetsPanel == null || TxtNoUserPresets == null) return;
            UserPresetsPanel.Children.Clear();
            TxtNoUserPresets.Visibility = _userPresets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var preset in _userPresets)
            {
                var btn = new Button
                {
                    Content = $"⭐ {preset.Name}",
                    Style = (Style)FindResource("PresetButtonStyle"),
                    Margin = new Thickness(2),
                    ToolTip = "Kliknij LPM aby zastosować • Kliknij PPM aby usunąć"
                };
                btn.MouseRightButtonUp += (s, e) =>
                {
                    if (MessageBox.Show($"Usunąć własny preset \"{preset.Name}\"?", "Usuń preset", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    {
                        _userPresets.Remove(preset);
                        SaveUserPresetsToDisk();
                        RefreshUserPresetsUI();
                        TxtStatus.Text = $"Usunięto preset: {preset.Name}";
                    }
                };
                btn.Click += (s, e) =>
                {
                    PushUndoState();
                    var ep = new EditParameters
                    {
                        Exposure = preset.Exposure,
                        Contrast = preset.Contrast,
                        Highlights = preset.Highlights,
                        Shadows = preset.Shadows,
                        Blacks = preset.Blacks,
                        Temperature = preset.Temperature,
                        Tint = preset.Tint,
                        Vibrance = preset.Vibrance,
                        Saturation = preset.Saturation,
                        SkinWarmth = preset.SkinWarmth,
                        FoliageSat = preset.FoliageSat,
                        SkyBlueSat = preset.SkyBlueSat,
                        CurveShadows = preset.CurveShadows,
                        CurveMidtones = preset.CurveMidtones,
                        CurveHighlights = preset.CurveHighlights,
                        SepiaTone = preset.SepiaTone,
                        TealOrange = preset.TealOrange,
                        CrossProcess = preset.CrossProcess,
                        FilmGrain = preset.FilmGrain,
                        MorningGlow = preset.MorningGlow,
                        Dehaze = preset.Dehaze,
                        NoiseReduction = preset.NoiseReduction,
                        SplitShadowHue = preset.SplitShadowHue,
                        SplitHighHue = preset.SplitHighHue,
                        SplitStrength = preset.SplitStrength,
                        Clarity = preset.Clarity,
                        Sharpen = preset.Sharpen,
                        Vignette = preset.Vignette
                    };
                    ApplyParametersToSliders(ep);
                    RenderLivePreview();
                    SaveSidecarForCurrentPhoto();
                    TxtStatus.Text = $"Zastosowano własny preset: {preset.Name}";
                };
                UserPresetsPanel.Children.Add(btn);
            }
        }
        #endregion

        #region Skanowanie bezpośrednio ze skanera (WIA)
        private void ScanFromScanner_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                TxtStatus.Text = "🖨️ Łączenie ze skanerem (Windows Image Acquisition)...";

                string targetFolder = !string.IsNullOrWhiteSpace(TxtCurrentPath.Text) && Directory.Exists(TxtCurrentPath.Text)
                    ? TxtCurrentPath.Text
                    : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FotoLabek_Skany");

                string? scannedFilePath = WiaScannerHelper.ScanFromDevice(targetFolder);

                if (string.IsNullOrEmpty(scannedFilePath) || !File.Exists(scannedFilePath))
                {
                    TxtStatus.Text = "Skanowanie anulowane.";
                    return;
                }

                LoadImagesFromFolder(targetFolder);
                var newItem = _currentImages.FirstOrDefault(x => string.Equals(x.FilePath, scannedFilePath, StringComparison.OrdinalIgnoreCase));
                if (newItem != null)
                {
                    FilmstripList.SelectedItem = newItem;
                    FilmstripList.ScrollIntoView(newItem);
                }

                TxtStatus.Text = $"🖨️ Zeskanowano i wczytano: {System.IO.Path.GetFileName(scannedFilePath)}";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd skanera: {ex.Message}";
                MessageBox.Show($"Nie udało się pobrać obrazu ze skanera:\n\n{ex.Message}",
                                "Foto labek PRO v4.0 - Skaner", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        #endregion

        #region Eksplorator folderów
        private void LoadDrivesAndFolders()
        {
            FolderTree.Items.Clear();

            try
            {
                var specialFolders = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                    System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
                };

                foreach (var path in specialFolders.Where(Directory.Exists))
                {
                    try
                    {
                        var node = new FolderNode(path) { Name = $"⭐ {System.IO.Path.GetFileName(path)}" };
                        AddDummySubFolder(node);
                        FolderTree.Items.Add(node);
                    }
                    catch { }
                }
            }
            catch { }

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady) continue;

                        var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.Name : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                        var rootNode = new FolderNode(drive.RootDirectory.FullName) { Name = label };
                        AddDummySubFolder(rootNode);
                        FolderTree.Items.Add(rootNode);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd napędów: {ex.Message}";
            }
        }

        private void AddDummySubFolder(FolderNode node)
        {
            try
            {
                if (Directory.EnumerateDirectories(node.FullPath).Any())
                {
                    node.SubFolders.Add(null);
                }
            }
            catch { }
        }

        private void FolderTree_Expanded(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is TreeViewItem tvi && tvi.Header is FolderNode node)
            {
                if (node.SubFolders.Count == 1 && node.SubFolders[0] == null)
                {
                    node.SubFolders.Clear();
                    try
                    {
                        var subDirs = Directory.GetDirectories(node.FullPath);
                        foreach (var dir in subDirs.OrderBy(d => d))
                        {
                            try
                            {
                                var dirInfo = new DirectoryInfo(dir);
                                if ((dirInfo.Attributes & FileAttributes.Hidden) != 0 || (dirInfo.Attributes & FileAttributes.System) != 0)
                                    continue;

                                var child = new FolderNode(dir);
                                AddDummySubFolder(child);
                                node.SubFolders.Add(child);
                            }
                            catch { }
                        }
                    }
                    catch (Exception ex)
                    {
                        TxtStatus.Text = $"Ograniczony dostęp: {ex.Message}";
                    }
                }
            }
        }

        private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is FolderNode selectedFolder)
            {
                LoadImagesFromFolder(selectedFolder.FullPath);
            }
        }

        private void LoadImagesFromFolder(string folderPath)
        {
            SaveSidecarForCurrentPhoto();
            TxtCurrentPath.Text = folderPath;
            _currentImages.Clear();
            _activeImageItem = null;

            try
            {
                var files = Directory.EnumerateFiles(folderPath)
                                     .Where(f => _supportedExtensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                                     .ToList();

                int blockedCount = 0;
                foreach (var file in files)
                {
                    try
                    {
                        if (!SecurityShield.ValidateImageFile(file, out _)) { blockedCount++; continue; }
                        var info = new FileInfo(file);
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.UriSource = new Uri(file);
                        bi.DecodePixelWidth = 160;
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.EndInit();
                        bi.Freeze();

                        var sidecar = TryLoadSidecar(file);

                        _currentImages.Add(new ImageItem
                        {
                            FilePath = file,
                            FileSizeBytes = info.Length,
                            Width = bi.PixelWidth,
                            Height = bi.PixelHeight,
                            Thumbnail = bi,
                            IsFlagged = sidecar?.IsFlagged ?? false,
                            HasEdits = sidecar?.Parameters?.HasAnyModification() ?? false
                        });
                    }
                    catch { }
                }

                TxtFilmstripCount.Text = $"{_currentImages.Count} zdjęć w katalogu";
                TxtStatus.Text = blockedCount > 0 ? $"Wczytano {_currentImages.Count} zdjęć (🛡️ Tarcza OGŚ zablokowała {blockedCount} podejrzanych plików)" : $"Wczytano {_currentImages.Count} zdjęć z: {folderPath}";

                if (_currentImages.Any())
                {
                    FilmstripList.SelectedIndex = 0;
                }
                else
                {
                    MainImageDisplay.Source = null;
                    TxtImagePlaceholder.Visibility = Visibility.Visible;
                    TxtImagePlaceholder.Text = LocalizationManager.Get("SelectImagePlaceholder");
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd katalogu: {ex.Message}";
            }
        }
        #endregion

        #region Wyświetlanie zdjęcia, EXIF, Sidecar i generowanie bufora
        private void FilmstripList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FilmstripList.SelectedItem is ImageItem item)
            {
                try
                {
                    // Zapisz ustawienia poprzedniego zdjęcia przed przełączeniem
                    SaveSidecarForCurrentPhoto();
                    _activeImageItem = item;
                    _undoStack.Clear();
                    _redoStack.Clear();
                    _isInteractiveCropMode = false;
                    if (BtnInteractiveCrop != null) BtnInteractiveCrop.IsChecked = false;
                    CropOverlayCanvas.Visibility = Visibility.Collapsed;

                    var fullBmp = new BitmapImage();
                    fullBmp.BeginInit();
                    fullBmp.UriSource = new Uri(item.FilePath);
                    fullBmp.CacheOption = BitmapCacheOption.OnLoad;
                    fullBmp.EndInit();
                    fullBmp.Freeze();

                    _originalLoadedBitmap = fullBmp;

                    var exif = ImageProcessor.ReadExifMetadata(item.FilePath, fullBmp.PixelWidth, fullBmp.PixelHeight);
                    TxtExifOverlay.Text = $"📷 {exif.CameraModel}   |   {exif.ExposureSettings}   |   {exif.Megapixels}";

                    if (fullBmp.PixelWidth > 1920)
                    {
                        var previewBmp = new BitmapImage();
                        previewBmp.BeginInit();
                        previewBmp.UriSource = new Uri(item.FilePath);
                        previewBmp.DecodePixelWidth = 1920;
                        previewBmp.CacheOption = BitmapCacheOption.OnLoad;
                        previewBmp.EndInit();
                        previewBmp.Freeze();
                        _previewSourceBitmap = previewBmp;
                    }
                    else
                    {
                        _previewSourceBitmap = fullBmp;
                    }

                    // Wczytaj indywidualny plik .labek lub wyzeruj suwaki dla czystego ujęcia
                    var sidecar = TryLoadSidecar(item.FilePath);
                    if (sidecar != null && sidecar.Parameters != null)
                    {
                        ApplyParametersToSliders(sidecar.Parameters);
                        TxtStatus.Text = $"Aktywny plik: {item.FileName} (wczytano indywidualne ustawienia .labek)";
                    }
                    else
                    {
                        ResetAllValues();
                        TxtStatus.Text = $"Aktywny plik: {item.FileName}";
                    }

                    _lastCommittedState = GetCurrentParameters().Clone();
                    RenderLivePreview();
                    ApplyZoomFit();
                }
                catch (Exception ex)
                {
                    TxtStatus.Text = $"Błąd wczytywania: {ex.Message}";
                }
            }
        }

        private EditParameters GetCurrentParameters()
        {
            return new EditParameters
            {
                Exposure = SliderExp?.Value ?? 0.0,
                Contrast = SliderContrast?.Value ?? 0.0,
                Highlights = SliderHighlights?.Value ?? 0.0,
                Shadows = SliderShadows?.Value ?? 0.0,
                Blacks = SliderBlacks?.Value ?? 0.0,
                Temperature = SliderTemp?.Value ?? 0.0,
                Tint = SliderTint?.Value ?? 0.0,
                Vibrance = SliderVibrance?.Value ?? 0.0,
                Saturation = SliderSat?.Value ?? 0.0,
                SkinWarmth = SliderSkin?.Value ?? 0.0,
                FoliageSat = SliderFoliage?.Value ?? 0.0,
                SkyBlueSat = SliderSky?.Value ?? 0.0,
                CurveShadows = SliderCurveS?.Value ?? 0.0,
                CurveMidtones = SliderCurveM?.Value ?? 0.0,
                CurveHighlights = SliderCurveH?.Value ?? 0.0,
                SepiaTone = SliderSepia?.Value ?? 0.0,
                TealOrange = SliderTealOrange?.Value ?? 0.0,
                CrossProcess = SliderCross?.Value ?? 0.0,
                FilmGrain = SliderGrain?.Value ?? 0.0,
                MorningGlow = SliderGlow?.Value ?? 0.0,
                Dehaze = SliderDehaze?.Value ?? 0.0,
                LutFilePath = _activeLutPath,
                LutStrength = SliderLutStr?.Value ?? 100.0,
                ActiveLut = _activeLut,
                HealSpots = _currentHealSpots.Select(s => new SpotHealPoint { NormX = s.NormX, NormY = s.NormY, RadiusNorm = s.RadiusNorm }).ToList(),
                NoiseReduction = SliderNoise?.Value ?? 0.0,
                SplitStrength = SliderSplitStr?.Value ?? 0.0,
                SplitShadowHue = SliderSplitSh?.Value ?? 210.0,
                SplitHighHue = SliderSplitHi?.Value ?? 40.0,
                GradExposure = SliderGradExp?.Value ?? 0.0,
                GradTemp = SliderGradTemp?.Value ?? 0.0,
                GradPosition = SliderGradPos?.Value ?? 0.45,
                GradFeather = SliderGradFeather?.Value ?? 0.25,
                RadialExposure = SliderRadExp?.Value ?? 0.0,
                RadialRadius = SliderRadRadius?.Value ?? 0.55,
                RadialFeather = 0.35,
                PerspectiveVertical = SliderPersp?.Value ?? 0.0,
                FlipHorizontal = _flipHorizontal,
                FlipVertical = _flipVertical,
                EnableFrame = ChkFrame?.IsChecked ?? false,
                FrameWidthPercent = SliderFrameW?.Value ?? 3.0,
                FrameColorIndex = ComboFrameColor?.SelectedIndex ?? 0,
                WatermarkLogoPath = _watermarkLogoPath,
                Clarity = SliderClarity?.Value ?? 0.0,
                Sharpen = SliderSharp?.Value ?? 0.0,
                Vignette = SliderVignette?.Value ?? 0.0,
                StraightenAngle = SliderStraighten?.Value ?? 0.0,
                Rotation = _currentRotation,
                IsCropped = _isCroppingActive,
                CropRectNorm = _currentCropRectNorm,
                EnableWatermark = ChkWatermark?.IsChecked ?? false,
                WatermarkText = TxtWatermarkText?.Text ?? "© OGŚ Photography",
                WatermarkOpacity = SliderWatermarkOp?.Value ?? 0.65,
                WatermarkPosition = ComboWatermarkPos?.SelectedIndex ?? 0,
                IsSplitCompare = BtnSplitCompare?.IsChecked == true && !_isShowingRawOriginal,
                SplitPosition = SliderSplit?.Value ?? 0.5,
                ShowClipping = BtnClipping?.IsChecked == true && !_isShowingRawOriginal
            };
        }

        private void RenderLivePreview()
        {
            if (_previewSourceBitmap == null) return;

            if (_isShowingRawOriginal)
            {
                MainImageDisplay.Source = _previewSourceBitmap;
                TxtImagePlaceholder.Visibility = Visibility.Collapsed;
                RenderRealRgbHistogram(_previewSourceBitmap);
                return;
            }

            var p = GetCurrentParameters();
            var processed = ImageProcessor.ApplyAdjustments(_previewSourceBitmap, p);

            MainImageDisplay.Source = processed;
            TxtImagePlaceholder.Visibility = Visibility.Collapsed;

            RenderRealRgbHistogram(processed);
            RenderCurveVisual();
        }
        #endregion

        #region Interaktywna Krzywa Tonalna
        private void CurveCanvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (CurveCanvas == null) return;
            Point pos = e.GetPosition(CurveCanvas);
            double w = CurveCanvas.ActualWidth > 0 ? CurveCanvas.ActualWidth : 300;
            double normX = pos.X / w;

            if (normX < 0.38) _draggingCurveNode = 0;
            else if (normX < 0.65) _draggingCurveNode = 1;
            else _draggingCurveNode = 2;

            CurveCanvas.CaptureMouse();
            UpdateCurveFromMouse(pos);
        }

        private void CurveCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggingCurveNode != -1)
            {
                UpdateCurveFromMouse(e.GetPosition(CurveCanvas));
            }
        }

        private void CurveCanvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggingCurveNode != -1)
            {
                _draggingCurveNode = -1;
                CurveCanvas.ReleaseMouseCapture();
            }
        }

        private void UpdateCurveFromMouse(Point pos)
        {
            double h = CurveCanvas.ActualHeight > 0 ? CurveCanvas.ActualHeight : 90;
            double normY = Math.Clamp(pos.Y / h, 0.0, 1.0);
            double val = Math.Clamp(Math.Round((0.5 - normY) * 100.0), -50, 50);

            if (_draggingCurveNode == 0 && SliderCurveS != null) SliderCurveS.Value = val;
            else if (_draggingCurveNode == 1 && SliderCurveM != null) SliderCurveM.Value = val;
            else if (_draggingCurveNode == 2 && SliderCurveH != null) SliderCurveH.Value = val;
        }
        #endregion

        #region Znak Wodny & Ramka Zdarzenia
        private void Watermark_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isUpdatingSliders)
            {
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
            }
        }

        private void WatermarkText_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isUpdatingSliders)
            {
                _renderDebounceTimer?.Stop();
                _renderDebounceTimer?.Start();
            }
        }

        private void WatermarkPos_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isUpdatingSliders)
            {
                RenderLivePreview();
                SaveSidecarForCurrentPhoto();
            }
        }
        #endregion

        #region Porównanie Przed / Po (Split View)
        private void BtnSplitCompare_Toggle(object sender, RoutedEventArgs e)
        {
            bool active = BtnSplitCompare.IsChecked == true;
            if (PanelSplitPos != null) PanelSplitPos.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (SliderSplit != null) SliderSplit.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

            RenderLivePreview();
            TxtStatus.Text = active ? "Włączono widok podziału Przed / Po" : "Wyłączono widok podziału";
        }

        private void ShowOriginal_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _isShowingRawOriginal = true;
            RenderLivePreview();
            TxtStatus.Text = "Podgląd oryginału (bez korekt)...";
        }

        private void ShowOriginal_MouseUp(object sender, MouseButtonEventArgs e)
        {
            _isShowingRawOriginal = false;
            RenderLivePreview();
            TxtStatus.Text = "Powrót do wersji wyedytowanej";
        }
        #endregion

        #region Zoom rolką myszki i Paning
        private void ImageScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (MainImageDisplay.Source == null) return;
            e.Handled = true;

            double factor = e.Delta > 0 ? 1.15 : 0.85;
            SetZoom(_currentZoom * factor);
        }

        private void SetZoom(double zoom)
        {
            _currentZoom = Math.Clamp(zoom, 0.05, 8.0);
            if (ImageScaleTransform != null)
            {
                ImageScaleTransform.ScaleX = _currentZoom;
                ImageScaleTransform.ScaleY = _currentZoom;
            }

            if (SliderManualZoom != null) SliderManualZoom.Value = _currentZoom;
            if (TxtZoomLevel != null) TxtZoomLevel.Text = $"{(_currentZoom * 100):F0}%";
        }

        private void SliderManualZoom_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (ImageScaleTransform != null && !_isUpdatingSliders)
            {
                _currentZoom = e.NewValue;
                ImageScaleTransform.ScaleX = _currentZoom;
                ImageScaleTransform.ScaleY = _currentZoom;
                if (TxtZoomLevel != null) TxtZoomLevel.Text = $"{(_currentZoom * 100):F0}%";
            }
        }

        private void Zoom100_Click(object sender, RoutedEventArgs e)
        {
            SetZoom(1.0);
            TxtStatus.Text = "Widok 100% (1:1)";
        }

        private void Zoom200_Click(object sender, RoutedEventArgs e)
        {
            SetZoom(2.0);
            TxtStatus.Text = "Widok 200% (2:1)";
        }

        private void ZoomFit_Click(object sender, RoutedEventArgs e)
        {
            ApplyZoomFit();
            TxtStatus.Text = "Dopasowano kadr do okna";
        }

        private void ApplyZoomFit()
        {
            if (MainImageDisplay.Source != null && ImageScrollViewer.ActualWidth > 0 && ImageScrollViewer.ActualHeight > 0)
            {
                var bmp = (BitmapSource)MainImageDisplay.Source;
                double sw = _currentRotation == 90 || _currentRotation == 270 ? bmp.PixelHeight : bmp.PixelWidth;
                double sh = _currentRotation == 90 || _currentRotation == 270 ? bmp.PixelWidth : bmp.PixelHeight;

                double scaleX = (ImageScrollViewer.ActualWidth - 30) / sw;
                double scaleY = (ImageScrollViewer.ActualHeight - 30) / sh;
                double fitZoom = Math.Min(scaleX, scaleY);
                if (fitZoom > 0) SetZoom(fitZoom);
            }
        }

        private void ImageScrollViewer_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_isWbPipetteActive || _isSpotHealActive || _isInteractiveCropMode) return;
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                _panStartPoint = e.GetPosition(ImageScrollViewer);
                _isPanning = true;
                ImageScrollViewer.CaptureMouse();
            }
        }

        private void ImageScrollViewer_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                Point current = e.GetPosition(ImageScrollViewer);
                double deltaX = _panStartPoint.X - current.X;
                double deltaY = _panStartPoint.Y - current.Y;

                ImageScrollViewer.ScrollToHorizontalOffset(ImageScrollViewer.HorizontalOffset + deltaX);
                ImageScrollViewer.ScrollToVerticalOffset(ImageScrollViewer.VerticalOffset + deltaY);

                _panStartPoint = current;
            }
        }

        private void ImageScrollViewer_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                ImageScrollViewer.ReleaseMouseCapture();
            }
        }

        private void RotateLeft_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _currentRotation = (_currentRotation - 90 + 360) % 360;
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = $"Kąt obrotu: {_currentRotation}°";
        }

        private void RotateRight_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            _currentRotation = (_currentRotation + 90) % 360;
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = $"Kąt obrotu: {_currentRotation}°";
        }
        #endregion

        #region Wielojęzyczność (PL / EN / DE / LT)
        private void ComboLang_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingSliders) return;
            if (ComboLang?.SelectedItem is ComboBoxItem item)
            {
                LocalizationManager.CurrentLanguage = item.Content?.ToString() ?? "PL";
                ApplyLocalization();
            }
        }

        private void ApplyLocalization()
        {
            if (_isUpdatingSliders) return;
            if (TabPhotoLib == null || BtnBatchExport == null || ExpPresets == null || ExpTone == null) return;

            try
            {
                TabPhotoLib.Content = LocalizationManager.Get("PhotoLibrary");
                if (TabCustomize != null) TabCustomize.Content = LocalizationManager.Get("Customize");
                if (BtnCopyRecipe != null) BtnCopyRecipe.Content = LocalizationManager.Get("CopyRecipe");
                if (BtnPasteRecipe != null) BtnPasteRecipe.Content = LocalizationManager.Get("PasteRecipe");
                if (BtnSavePreset != null) BtnSavePreset.Content = LocalizationManager.Get("SavePreset");
                if (BtnScan != null) BtnScan.Content = LocalizationManager.Get("ScanBtn");
                BtnBatchExport.Content = LocalizationManager.Get("BatchExport");
                if (BtnSaveAs != null) BtnSaveAs.Content = LocalizationManager.Get("SaveAs");
                if (BtnWbPipette != null) BtnWbPipette.Content = LocalizationManager.Get("WbPipette");
                if (BtnSpotHeal != null) BtnSpotHeal.Content = LocalizationManager.Get("SpotHealBtn");
                if (ExpLut3D != null) ExpLut3D.Header = LocalizationManager.Get("LutHeader");
                if (LblDehaze != null) LblDehaze.Text = LocalizationManager.Get("Dehaze");
                if (ChkStripMetadata != null) ChkStripMetadata.Content = LocalizationManager.Get("StripMeta");
                if (BtnClipping != null) BtnClipping.Content = LocalizationManager.Get("ClippingBtn");
                if (BtnSplitCompare != null) BtnSplitCompare.Content = LocalizationManager.Get("SplitView");
                if (BtnShowOrig != null) BtnShowOrig.Content = LocalizationManager.Get("ShowOriginal");
                if (BtnZoomFit != null) BtnZoomFit.Content = LocalizationManager.Get("Fit");
                if (LblZoom != null) LblZoom.Text = LocalizationManager.Get("Zoom");
                if (LblFoldersHeader != null) LblFoldersHeader.Text = LocalizationManager.Get("FoldersDrives");
                if (LblHistoHeader != null) LblHistoHeader.Text = LocalizationManager.Get("Histogram");
                if (TabPresets != null) TabPresets.Header = LocalizationManager.Get("TabPresets");
                if (TabLight != null) TabLight.Header = LocalizationManager.Get("TabLight");
                if (TabMasks != null) TabMasks.Header = LocalizationManager.Get("TabMasks");
                if (TabExport != null) TabExport.Header = LocalizationManager.Get("TabExport");
                if (ExpUserPresets != null) ExpUserPresets.Header = LocalizationManager.Get("UserPresetsHeader");
                ExpPresets.Header = LocalizationManager.Get("PresetsHeader");
                ExpTone.Header = LocalizationManager.Get("ToneHeader");
                if (ExpCurves != null) ExpCurves.Header = LocalizationManager.Get("CurvesHeader");
                if (ExpColor != null) ExpColor.Header = LocalizationManager.Get("ColorHeader");
                if (ExpCreative != null) ExpCreative.Header = LocalizationManager.Get("CreativeHeader");
                if (ExpLocalFilters != null) ExpLocalFilters.Header = LocalizationManager.Get("LocalFiltersHeader");
                if (ExpOptics != null) ExpOptics.Header = LocalizationManager.Get("OpticsHeader");
                if (ExpGeometry != null) ExpGeometry.Header = LocalizationManager.Get("GeometryHeader");
                if (ExpFrame != null) ExpFrame.Header = LocalizationManager.Get("FrameHeader");
                if (ExpWatermark != null) ExpWatermark.Header = LocalizationManager.Get("WatermarkHeader");
                if (ExpColorSpace != null) ExpColorSpace.Header = LocalizationManager.Get("ColorSpaceHeader");
                if (LblOutputColor != null) LblOutputColor.Text = LocalizationManager.Get("OutputColorSpace");
                if (ChkEmbedProfile != null) ChkEmbedProfile.Content = LocalizationManager.Get("EmbedICC");
                if (LblCropAspect != null) LblCropAspect.Text = LocalizationManager.Get("CropAspect");
                if (BtnInteractiveCrop != null) BtnInteractiveCrop.Content = LocalizationManager.Get("InteractiveCrop");
                if (BtnApplyCrop != null) BtnApplyCrop.Content = LocalizationManager.Get("ApplyCrop");
                if (BtnResetCrop != null) BtnResetCrop.Content = LocalizationManager.Get("ResetCrop");
                if (LblStraighten != null) LblStraighten.Text = LocalizationManager.Get("StraightenAngle");
                if (LblExp != null) LblExp.Text = LocalizationManager.Get("Exposure");
                if (LblContrast != null) LblContrast.Text = LocalizationManager.Get("Contrast");
                if (LblHighlights != null) LblHighlights.Text = LocalizationManager.Get("Highlights");
                if (LblShadows != null) LblShadows.Text = LocalizationManager.Get("Shadows");
                if (LblBlacks != null) LblBlacks.Text = LocalizationManager.Get("Blacks");
                if (LblTemp != null) LblTemp.Text = LocalizationManager.Get("Temp");
                if (LblTint != null) LblTint.Text = LocalizationManager.Get("Tint");
                if (LblVibrance != null) LblVibrance.Text = LocalizationManager.Get("Vibrance");
                if (LblSat != null) LblSat.Text = LocalizationManager.Get("Saturation");
                if (LblSkin != null) LblSkin.Text = LocalizationManager.Get("SkinWarmth");
                if (LblFoliage != null) LblFoliage.Text = LocalizationManager.Get("Foliage");
                if (LblSky != null) LblSky.Text = LocalizationManager.Get("Sky");
                if (LblClarity != null) LblClarity.Text = LocalizationManager.Get("Clarity");
                if (LblSharp != null) LblSharp.Text = LocalizationManager.Get("Sharpen");
                if (LblNoise != null) LblNoise.Text = LocalizationManager.Get("Noise");
                if (LblVignette != null) LblVignette.Text = LocalizationManager.Get("Vignette");
                if (BtnResetAll != null) BtnResetAll.Content = LocalizationManager.Get("ResetSliders");
                if (TxtStatus != null) TxtStatus.Text = LocalizationManager.Get("StatusReady");
            }
            catch { }
        }
        #endregion

        #region Bank 30 Profesjonalnych Presetów i Inteligentnych Automatów
        private void ResetAllValues()
        {
            _isUpdatingSliders = true;
            if (SliderExp != null) SliderExp.Value = 0;
            if (SliderContrast != null) SliderContrast.Value = 0;
            if (SliderHighlights != null) SliderHighlights.Value = 0;
            if (SliderShadows != null) SliderShadows.Value = 0;
            if (SliderBlacks != null) SliderBlacks.Value = 0;
            if (SliderTemp != null) SliderTemp.Value = 0;
            if (SliderTint != null) SliderTint.Value = 0;
            if (SliderVibrance != null) SliderVibrance.Value = 0;
            if (SliderSat != null) SliderSat.Value = 0;
            if (SliderSkin != null) SliderSkin.Value = 0;
            if (SliderFoliage != null) SliderFoliage.Value = 0;
            if (SliderSky != null) SliderSky.Value = 0;
            if (SliderCurveS != null) SliderCurveS.Value = 0;
            if (SliderCurveM != null) SliderCurveM.Value = 0;
            if (SliderCurveH != null) SliderCurveH.Value = 0;
            if (SliderSepia != null) SliderSepia.Value = 0;
            if (SliderTealOrange != null) SliderTealOrange.Value = 0;
            if (SliderCross != null) SliderCross.Value = 0;
            if (SliderGrain != null) SliderGrain.Value = 0;
            if (SliderGlow != null) SliderGlow.Value = 0;
            if (SliderDehaze != null) SliderDehaze.Value = 0;
            if (SliderLutStr != null) SliderLutStr.Value = 100;
            _activeLut = null;
            _activeLutPath = string.Empty;
            if (TxtLutName != null) TxtLutName.Text = "Brak aktywnego profilu 3D LUT";
            _currentHealSpots.Clear();
            if (TxtSpotCount != null) TxtSpotCount.Text = "Plamki: 0";
            if (SliderNoise != null) SliderNoise.Value = 0;
            if (SliderSplitStr != null) SliderSplitStr.Value = 0;
            if (SliderSplitSh != null) SliderSplitSh.Value = 210;
            if (SliderSplitHi != null) SliderSplitHi.Value = 40;
            if (SliderGradExp != null) SliderGradExp.Value = 0;
            if (SliderGradTemp != null) SliderGradTemp.Value = 0;
            if (SliderGradPos != null) SliderGradPos.Value = 0.45;
            if (SliderGradFeather != null) SliderGradFeather.Value = 0.25;
            if (SliderRadExp != null) SliderRadExp.Value = 0;
            if (SliderRadRadius != null) SliderRadRadius.Value = 0.55;
            if (SliderPersp != null) SliderPersp.Value = 0;
            if (SliderClarity != null) SliderClarity.Value = 0;
            if (SliderSharp != null) SliderSharp.Value = 0;
            if (SliderVignette != null) SliderVignette.Value = 0;
            if (SliderStraighten != null) SliderStraighten.Value = 0;
            if (ChkFrame != null) ChkFrame.IsChecked = false;
            _currentRotation = 0;
            _flipHorizontal = false;
            _flipVertical = false;
            _isCroppingActive = false;
            _currentCropRectNorm = new Rect(0, 0, 1, 1);
            _isUpdatingSliders = false;
            RefreshSliderValueLabels();
        }

        private void ApplyPresetComplete(string statusMsg)
        {
            RefreshSliderValueLabels();
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = statusMsg;
        }

        // --- KOLEKCJA PODLASIE & NATURA (6 PROFILI) ---
        private void PresetPodlasieChata_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.1; SliderContrast.Value = 18; SliderHighlights.Value = -25; SliderShadows.Value = 30;
            SliderTemp.Value = 22; SliderTint.Value = 4; SliderSkin.Value = 24; SliderFoliage.Value = 22;
            SliderVibrance.Value = 16; SliderClarity.Value = 22; SliderSharp.Value = 20; SliderVignette.Value = -10;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Chata w Słońcu (Ochra i Zieleń)");
        }

        private void PresetPodlasieCerkiew_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.15; SliderContrast.Value = 10; SliderHighlights.Value = -35; SliderShadows.Value = 25;
            SliderBlacks.Value = 15; SliderCurveS.Value = 15; SliderTemp.Value = 30; SliderTint.Value = 6;
            SliderSkin.Value = 18; SliderGlow.Value = 32; SliderVibrance.Value = 12; SliderVignette.Value = -14;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Złota Cerkiew (Nostalgia)");
        }

        private void PresetPodlasieBrzeziniak_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.2; SliderContrast.Value = -12; SliderHighlights.Value = -20; SliderShadows.Value = 35;
            SliderBlacks.Value = 22; SliderCurveM.Value = 14; SliderTemp.Value = 24; SliderTint.Value = 8;
            SliderSkin.Value = 25; SliderGlow.Value = 55; SliderClarity.Value = -10; SliderVignette.Value = -12;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Brzeziniak we Mgle");
        }

        private void PresetPodlasieRozlewisko_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 28; SliderHighlights.Value = -40; SliderShadows.Value = 35; SliderBlacks.Value = -12;
            SliderSky.Value = 38; SliderFoliage.Value = 32; SliderVibrance.Value = 26; SliderClarity.Value = 38; SliderSharp.Value = 42;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Rozlewisko (Detal & Woda)");
        }

        private void PresetPodlasieSzron_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.1; SliderContrast.Value = 20; SliderHighlights.Value = -30; SliderShadows.Value = 25;
            SliderTemp.Value = 12; SliderSky.Value = 24; SliderSkin.Value = 16; SliderGlow.Value = 22; SliderClarity.Value = 24;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Poranny Szron (Świt)");
        }

        private void PresetPodlasieDrewno_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 26; SliderHighlights.Value = -35; SliderShadows.Value = 30; SliderBlacks.Value = -14;
            SliderTemp.Value = -6; SliderSky.Value = 20; SliderSkin.Value = 22; SliderClarity.Value = 40; SliderSharp.Value = 38; SliderVignette.Value = -12;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Podlasie – Drewno i Szron (Kontrast)");
        }

        private void SmartAutoAnalyze_Click(object sender, RoutedEventArgs e)
        {
            if (_previewSourceBitmap == null) return;
            var auto = ImageProcessor.AnalyzeImageForAuto(_previewSourceBitmap);
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = auto.SuggestedExposure; SliderContrast.Value = auto.SuggestedContrast;
            SliderHighlights.Value = auto.SuggestedHighlights; SliderShadows.Value = auto.SuggestedShadows;
            SliderTemp.Value = auto.SuggestedTemp; SliderTint.Value = auto.SuggestedTint;
            SliderVibrance.Value = auto.SuggestedVibrance; SliderClarity.Value = 18; SliderSharp.Value = 25;
            _isUpdatingSliders = false;
            ApplyPresetComplete($"Smart Auto AI: Ekspozycja {auto.SuggestedExposure:+0.0;-0.0} EV, Temp {auto.SuggestedTemp:+0;-0}, Cienie {auto.SuggestedShadows:+0;-0}");
        }

        private void AutoWhiteBalance_Click(object sender, RoutedEventArgs e)
        {
            if (_previewSourceBitmap == null) return;
            var auto = ImageProcessor.AnalyzeImageForAuto(_previewSourceBitmap);
            PushUndoState(); _isUpdatingSliders = true;
            SliderTemp.Value = auto.SuggestedTemp; SliderTint.Value = auto.SuggestedTint;
            _isUpdatingSliders = false;
            ApplyPresetComplete($"Auto Balans Bieli: Temp {auto.SuggestedTemp}, Tinta {auto.SuggestedTint}");
        }

        private void AutoContrastTone_Click(object sender, RoutedEventArgs e)
        {
            if (_previewSourceBitmap == null) return;
            var auto = ImageProcessor.AnalyzeImageForAuto(_previewSourceBitmap);
            PushUndoState(); _isUpdatingSliders = true;
            SliderExp.Value = auto.SuggestedExposure; SliderContrast.Value = 24;
            SliderHighlights.Value = auto.SuggestedHighlights; SliderShadows.Value = auto.SuggestedShadows;
            SliderBlacks.Value = -10; SliderCurveS.Value = -10; SliderCurveH.Value = 12;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Auto Kontrast i Rozpiętość Tonalna");
        }

        private void PresetHDR_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 25; SliderHighlights.Value = -70; SliderShadows.Value = 65; SliderBlacks.Value = -20;
            SliderCurveS.Value = 25; SliderCurveH.Value = -20; SliderClarity.Value = 35; SliderSharp.Value = 30;
            SliderVibrance.Value = 30; SliderSat.Value = 12; SliderVignette.Value = -10;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: HDR Naturalny");
        }

        private void PresetTealOrange_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderTealOrange.Value = 75; SliderContrast.Value = 25; SliderBlacks.Value = -12;
            SliderSkin.Value = 20; SliderVibrance.Value = 15; SliderVignette.Value = -18;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Teal & Orange (Kinowy Hollywood)");
        }

        private void PresetKodakPortra_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.2; SliderContrast.Value = -10; SliderHighlights.Value = -25; SliderShadows.Value = 30;
            SliderBlacks.Value = 20; SliderTemp.Value = 10; SliderTint.Value = 5; SliderSkin.Value = 22;
            SliderVibrance.Value = 15; SliderSat.Value = -6; SliderGrain.Value = 20;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Kodak Portra 400 (Klisza analogowa)");
        }

        private void PresetFujiVelvia_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 32; SliderBlacks.Value = -15; SliderFoliage.Value = 35; SliderSky.Value = 40;
            SliderVibrance.Value = 35; SliderSat.Value = 18; SliderClarity.Value = 25; SliderSharp.Value = 35;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Fuji Velvia 50 (Slajd krajobrazowy)");
        }

        private void PresetGoldenHour_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.2; SliderContrast.Value = 15; SliderHighlights.Value = -35; SliderShadows.Value = 25;
            SliderTemp.Value = 28; SliderTint.Value = 6; SliderSkin.Value = 20; SliderCurveM.Value = 12;
            SliderVibrance.Value = 20; SliderVignette.Value = -15;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Złota Godzina (Golden Hour)");
        }

        private void PresetNordic_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.1; SliderContrast.Value = 18; SliderHighlights.Value = -40; SliderShadows.Value = 20;
            SliderTemp.Value = -22; SliderTint.Value = -4; SliderSky.Value = 30; SliderFoliage.Value = -25;
            SliderVibrance.Value = -10; SliderVignette.Value = -12;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Zimowy / Nordic Mood");
        }

        private void PresetCyberpunk_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = -0.2; SliderContrast.Value = 40; SliderHighlights.Value = -45; SliderShadows.Value = 15;
            SliderTemp.Value = -25; SliderTint.Value = 28; SliderSky.Value = 40; SliderVibrance.Value = 45;
            SliderClarity.Value = 35; SliderVignette.Value = -28;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Cyberpunk Neon");
        }

        private void PresetCrossProcess_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderCross.Value = 80; SliderContrast.Value = 25; SliderVibrance.Value = 20; SliderVignette.Value = -22; SliderGrain.Value = 25;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Cross Process (Lomografia)");
        }

        private void PresetMatte_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 20; SliderBlacks.Value = 40; SliderCurveS.Value = 35; SliderHighlights.Value = -30;
            SliderShadows.Value = 15; SliderTemp.Value = -6; SliderVibrance.Value = -15; SliderVignette.Value = -18;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Kinowy Matte / Fade");
        }

        private void PresetPortrait_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.2; SliderContrast.Value = -8; SliderHighlights.Value = -15; SliderShadows.Value = 20;
            SliderTemp.Value = 8; SliderTint.Value = 2; SliderSkin.Value = 15; SliderClarity.Value = -12;
            SliderVibrance.Value = 12; SliderVignette.Value = -15;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Portret Miękki");
        }

        private void PresetLandscape_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderContrast.Value = 25; SliderHighlights.Value = -45; SliderShadows.Value = 35; SliderBlacks.Value = -10;
            SliderFoliage.Value = 30; SliderSky.Value = 35; SliderCurveH.Value = 15; SliderClarity.Value = 25;
            SliderSharp.Value = 40; SliderVignette.Value = -8;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Krajobraz / Natura");
        }

        private void PresetSepia_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderSepia.Value = 85; SliderContrast.Value = 22; SliderBlacks.Value = 15; SliderVignette.Value = -25; SliderGrain.Value = 20;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Sepia Archiwalna");
        }

        private void PresetRetro70s_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderSepia.Value = 35; SliderTemp.Value = 18; SliderBlacks.Value = 35; SliderCurveS.Value = 25;
            SliderContrast.Value = -10; SliderSat.Value = -20; SliderGrain.Value = 45; SliderVignette.Value = -22;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Retro 1970s (Klisza i Ziarno)");
        }

        private void PresetBW_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderSat.Value = -100; SliderVibrance.Value = -100; SliderContrast.Value = 42; SliderHighlights.Value = -25;
            SliderShadows.Value = 25; SliderBlacks.Value = -30; SliderCurveS.Value = -15; SliderCurveH.Value = 20;
            SliderClarity.Value = 35; SliderSharp.Value = 35; SliderVignette.Value = -20;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: B&W Fine Art (Głęboka czerń)");
        }

        private void PresetBWStreet_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderSat.Value = -100; SliderVibrance.Value = -100; SliderContrast.Value = 50; SliderBlacks.Value = -20;
            SliderClarity.Value = 45; SliderGrain.Value = 55; SliderVignette.Value = -25;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: B&W Street (Kontrastowy z ziarnem)");
        }

        private void PresetShadowRescue_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderShadows.Value = 85; SliderBlacks.Value = 20; SliderCurveS.Value = 30; SliderContrast.Value = 10; SliderClarity.Value = 15;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Ratowanie głębokich cieni");
        }

        private void PresetHighlightRescue_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderHighlights.Value = -95; SliderExp.Value = -0.3; SliderCurveH.Value = -30; SliderContrast.Value = 15; SliderSky.Value = 25;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Tłumienie i ratowanie przepałów");
        }

        private void PresetDehaze_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderDehaze.Value = 55; SliderContrast.Value = 15; SliderClarity.Value = 30; SliderSharp.Value = 25; SliderVibrance.Value = 15;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Usuwanie zamglenia (Dehaze)");
        }

        private void PresetNightBoost_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState(); ResetAllValues(); _isUpdatingSliders = true;
            SliderExp.Value = 0.9; SliderShadows.Value = 75; SliderHighlights.Value = -50; SliderCurveS.Value = 25;
            SliderCurveM.Value = 20; SliderContrast.Value = 15; SliderTemp.Value = -8; SliderNoise.Value = 35;
            _isUpdatingSliders = false;
            ApplyPresetComplete("Zastosowano: Noc / Rozjaśnianie ciemnych kadrów");
        }
        #endregion

        #region Suwaki, Histogram RGB i Krzywe
        private void RefreshSliderValueLabels()
        {
            if (TxtValExp != null && SliderExp != null) TxtValExp.Text = $"{SliderExp.Value:F1} EV";
            if (TxtValContrast != null && SliderContrast != null) TxtValContrast.Text = ((int)SliderContrast.Value).ToString();
            if (TxtValHighlights != null && SliderHighlights != null) TxtValHighlights.Text = ((int)SliderHighlights.Value).ToString();
            if (TxtValShadows != null && SliderShadows != null) TxtValShadows.Text = ((int)SliderShadows.Value).ToString();
            if (TxtValBlacks != null && SliderBlacks != null) TxtValBlacks.Text = ((int)SliderBlacks.Value).ToString();
            if (TxtValTemp != null && SliderTemp != null) TxtValTemp.Text = ((int)SliderTemp.Value).ToString();
            if (TxtValTint != null && SliderTint != null) TxtValTint.Text = ((int)SliderTint.Value).ToString();
            if (TxtValVibrance != null && SliderVibrance != null) TxtValVibrance.Text = ((int)SliderVibrance.Value).ToString();
            if (TxtValSat != null && SliderSat != null) TxtValSat.Text = ((int)SliderSat.Value).ToString();
            if (TxtValSkin != null && SliderSkin != null) TxtValSkin.Text = ((int)SliderSkin.Value).ToString();
            if (TxtValFoliage != null && SliderFoliage != null) TxtValFoliage.Text = ((int)SliderFoliage.Value).ToString();
            if (TxtValSky != null && SliderSky != null) TxtValSky.Text = ((int)SliderSky.Value).ToString();
            if (TxtValCurveS != null && SliderCurveS != null) TxtValCurveS.Text = ((int)SliderCurveS.Value).ToString();
            if (TxtValCurveM != null && SliderCurveM != null) TxtValCurveM.Text = ((int)SliderCurveM.Value).ToString();
            if (TxtValCurveH != null && SliderCurveH != null) TxtValCurveH.Text = ((int)SliderCurveH.Value).ToString();
            if (TxtValTealOrange != null && SliderTealOrange != null) TxtValTealOrange.Text = ((int)SliderTealOrange.Value).ToString();
            if (TxtValCross != null && SliderCross != null) TxtValCross.Text = ((int)SliderCross.Value).ToString();
            if (TxtValSepia != null && SliderSepia != null) TxtValSepia.Text = ((int)SliderSepia.Value).ToString();
            if (TxtValGrain != null && SliderGrain != null) TxtValGrain.Text = ((int)SliderGrain.Value).ToString();
            if (TxtValGlow != null && SliderGlow != null) TxtValGlow.Text = ((int)SliderGlow.Value).ToString();
            if (TxtValDehaze != null && SliderDehaze != null) TxtValDehaze.Text = ((int)SliderDehaze.Value).ToString();
            if (TxtValLutStr != null && SliderLutStr != null) TxtValLutStr.Text = $"{(int)SliderLutStr.Value}%";
            if (TxtValSpotRad != null && SliderSpotRad != null) TxtValSpotRad.Text = $"{SliderSpotRad.Value:F1}%";
            if (TxtValNoise != null && SliderNoise != null) TxtValNoise.Text = ((int)SliderNoise.Value).ToString();
            if (TxtValSplitStr != null && SliderSplitStr != null) TxtValSplitStr.Text = ((int)SliderSplitStr.Value).ToString();
            if (TxtValSplitSh != null && SliderSplitSh != null) TxtValSplitSh.Text = $"{(int)SliderSplitSh.Value}°";
            if (TxtValSplitHi != null && SliderSplitHi != null) TxtValSplitHi.Text = $"{(int)SliderSplitHi.Value}°";
            if (TxtValGradExp != null && SliderGradExp != null) TxtValGradExp.Text = $"{SliderGradExp.Value:F1} EV";
            if (TxtValGradTemp != null && SliderGradTemp != null) TxtValGradTemp.Text = ((int)SliderGradTemp.Value).ToString();
            if (TxtValGradPos != null && SliderGradPos != null) TxtValGradPos.Text = $"{(SliderGradPos.Value * 100):F0}%";
            if (TxtValGradFeather != null && SliderGradFeather != null) TxtValGradFeather.Text = $"{(SliderGradFeather.Value * 100):F0}%";
            if (TxtValRadExp != null && SliderRadExp != null) TxtValRadExp.Text = $"{SliderRadExp.Value:F1} EV";
            if (TxtValRadRadius != null && SliderRadRadius != null) TxtValRadRadius.Text = $"{(SliderRadRadius.Value * 100):F0}%";
            if (TxtValPersp != null && SliderPersp != null) TxtValPersp.Text = ((int)SliderPersp.Value).ToString();
            if (TxtValFrameW != null && SliderFrameW != null) TxtValFrameW.Text = $"{(int)SliderFrameW.Value}%";
            if (TxtValJpegQ != null && SliderJpegQ != null) TxtValJpegQ.Text = $"{(int)SliderJpegQ.Value}%";
            if (TxtValWatermarkOp != null && SliderWatermarkOp != null) TxtValWatermarkOp.Text = $"{(SliderWatermarkOp.Value * 100):F0}%";
            if (TxtValClarity != null && SliderClarity != null) TxtValClarity.Text = ((int)SliderClarity.Value).ToString();
            if (TxtValSharp != null && SliderSharp != null) TxtValSharp.Text = ((int)SliderSharp.Value).ToString();
            if (TxtValVignette != null && SliderVignette != null) TxtValVignette.Text = ((int)SliderVignette.Value).ToString();
            if (TxtValStraighten != null && SliderStraighten != null) TxtValStraighten.Text = $"{SliderStraighten.Value:F1}°";
            if (TxtValSplit != null && SliderSplit != null) TxtValSplit.Text = $"{(SliderSplit.Value * 100):F0}%";
        }

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSliders) return;
            RefreshSliderValueLabels();

            if (_renderDebounceTimer != null)
            {
                _renderDebounceTimer.Stop();
                _renderDebounceTimer.Start();
            }
        }

        private void ResetSliders_Click(object sender, RoutedEventArgs e)
        {
            PushUndoState();
            ResetAllValues();
            RenderLivePreview();
            SaveSidecarForCurrentPhoto();
            TxtStatus.Text = "Wszystkie parametry korekcji zresetowane do zera";
        }

        private void RenderRealRgbHistogram(BitmapSource source)
        {
            if (HistogramCanvas == null) return;
            HistogramCanvas.Children.Clear();

            var hist = ImageProcessor.CalculateHistogram(source);
            double w = HistogramCanvas.ActualWidth > 0 ? HistogramCanvas.ActualWidth : 340;
            double h = HistogramCanvas.ActualHeight > 0 ? HistogramCanvas.ActualHeight : 78;
            double max = Math.Max(1.0, hist.MaxCount);

            DrawChannelPolygon(hist.R, max, w, h, Color.FromArgb(110, 255, 60, 60), Brushes.Red);
            DrawChannelPolygon(hist.G, max, w, h, Color.FromArgb(100, 60, 230, 90), Brushes.LimeGreen);
            DrawChannelPolygon(hist.B, max, w, h, Color.FromArgb(110, 60, 150, 255), Brushes.DodgerBlue);
        }

        private void DrawChannelPolygon(int[] bins, double max, double w, double h, Color fillColor, Brush strokeBrush)
        {
            var pts = new PointCollection { new Point(0, h) };
            for (int i = 0; i < 256; i += 2)
            {
                double x = (i / 255.0) * w;
                double normY = Math.Min(1.0, bins[i] / max);
                double y = h - (normY * (h - 4));
                pts.Add(new Point(x, y));
            }
            pts.Add(new Point(w, h));

            HistogramCanvas.Children.Add(new Polygon
            {
                Points = pts,
                Fill = new SolidColorBrush(fillColor),
                Stroke = strokeBrush,
                StrokeThickness = 1.0
            });
        }

        private void RenderCurveVisual()
        {
            if (CurveCanvas == null) return;
            CurveCanvas.Children.Clear();

            double w = CurveCanvas.ActualWidth > 0 ? CurveCanvas.ActualWidth : 340;
            double h = CurveCanvas.ActualHeight > 0 ? CurveCanvas.ActualHeight : 90;

            CurveCanvas.Children.Add(new Line
            {
                X1 = 0, Y1 = h, X2 = w, Y2 = 0,
                Stroke = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 2, 2 }
            });

            double cs = SliderCurveS?.Value ?? 0.0;
            double cm = SliderCurveM?.Value ?? 0.0;
            double ch = SliderCurveH?.Value ?? 0.0;

            Point p0 = new Point(0, h);
            Point p1 = new Point(w * 0.25, Math.Clamp((h * 0.75) - (cs * 0.6), 4, h - 4));
            Point p2 = new Point(w * 0.50, Math.Clamp((h * 0.50) - (cm * 0.6), 4, h - 4));
            Point p3 = new Point(w * 0.75, Math.Clamp((h * 0.25) - (ch * 0.6), 4, h - 4));
            Point p4 = new Point(w, 0);

            CurveCanvas.Children.Add(new Polyline
            {
                Stroke = Brushes.DeepSkyBlue,
                StrokeThickness = 2,
                Points = new PointCollection { p0, p1, p2, p3, p4 }
            });

            DrawCurveHandle(p1);
            DrawCurveHandle(p2);
            DrawCurveHandle(p3);
        }

        private void DrawCurveHandle(Point pt)
        {
            var dot = new Ellipse { Width = 9, Height = 9, Fill = Brushes.White, Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2 };
            Canvas.SetLeft(dot, pt.X - 4.5);
            Canvas.SetTop(dot, pt.Y - 4.5);
            CurveCanvas.Children.Add(dot);
        }
        #endregion

        #region ZAPIS JEDNEGO PLIKU ORAZ EKSPORT WSADOWY (BATCH Z .LABEK)
        private int GetExportMaxSidePx()
        {
            int idx = ComboExportSize?.SelectedIndex ?? 0;
            return idx switch
            {
                1 => 2048,
                2 => 1920,
                3 => 1280,
                _ => 0
            };
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (_originalLoadedBitmap == null || FilmstripList.SelectedItem is not ImageItem item)
            {
                MessageBox.Show("Najpierw zaznacz zdjęcie na dolnej taśmie miniatur.", "Foto labek PRO", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var saveDlg = new SaveFileDialog
            {
                Title = "Zapisz wyedytowane zdjęcie",
                FileName = $"{System.IO.Path.GetFileNameWithoutExtension(item.FileName)}_lab.jpg",
                Filter = "Plik JPEG (*.jpg)|*.jpg|Plik PNG (*.png)|*.png|Plik TIFF (*.tif)|*.tif|Wszystkie pliki (*.*)|*.*",
                DefaultExt = ".jpg"
            };

            if (saveDlg.ShowDialog() == true)
            {
                try
                {
                    bool embedSRGB = ChkEmbedProfile?.IsChecked ?? true;
                    string colorProfileDesc = embedSRGB ? "z profilem sRGB" : "bez profilu ICC";

                    TxtStatus.Text = $"Przetwarzanie pełnej rozdzielczości ({colorProfileDesc}) i zapis...";

                    var p = GetCurrentParameters();
                    p.IsSplitCompare = false;
                    p.ShowClipping = false;

                    int maxSide = GetExportMaxSidePx();
                    int jpegQ = (int)(SliderJpegQ?.Value ?? 95);
                    var finalRender = ImageProcessor.ApplyAdjustments(_originalLoadedBitmap, p);
                    finalRender = ImageProcessor.ResizeIfNeeded(finalRender, maxSide);
                    ImageProcessor.SaveToFile(finalRender, saveDlg.FileName, jpegQ, embedSRGB);

                    TxtStatus.Text = $"Zapisano pomyślnie ({colorProfileDesc}): {System.IO.Path.GetFileName(saveDlg.FileName)}";
                    MessageBox.Show($"{LocalizationManager.Get("ExportDone")}\n\nLokalizacja:\n{saveDlg.FileName}",
                                    "Foto labek PRO v4.0", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Błąd podczas zapisu pliku:\n{ex.Message}", "Błąd eksportu", MessageBoxButton.OK, MessageBoxImage.Error);
                    TxtStatus.Text = $"Błąd zapisu: {ex.Message}";
                }
            }
        }

        private void BatchExport_Click(object sender, RoutedEventArgs e)
        {
            if (_currentImages.Count == 0)
            {
                MessageBox.Show("W bieżącym folderze nie ma żadnych zdjęć do przetworzenia.", "Eksport serii", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveSidecarForCurrentPhoto();

            var folderDlg = new OpenFolderDialog
            {
                Title = "Wybierz folder docelowy dla wyeksportowanej serii zdjęć"
            };

            if (folderDlg.ShowDialog() == true)
            {
                string targetDir = folderDlg.FolderName;
                var activeParams = GetCurrentParameters();
                activeParams.IsSplitCompare = false;
                activeParams.ShowClipping = false;
                bool embedSRGB = ChkEmbedProfile?.IsChecked ?? true;

                var itemsToExport = _currentImages.ToList();
                var flaggedItems = _currentImages.Where(x => x.IsFlagged).ToList();
                if (flaggedItems.Count > 0)
                {
                    var res = MessageBox.Show(
                        $"Masz {flaggedItems.Count} oznaczonych (★) zdjęć.\n\nKliknij TAK, aby wyeksportować TYLKO oznaczone (★).\nKliknij NIE, aby wyeksportować wszystkie {_currentImages.Count} zdjęć z folderu.",
                        "Eksport serii – wybór zakresu",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question);
                    if (res == MessageBoxResult.Cancel) return;
                    if (res == MessageBoxResult.Yes) itemsToExport = flaggedItems;
                }

                bool usePerPhotoSidecar = false;
                if (itemsToExport.Any(x => x.HasEdits))
                {
                    var modeRes = MessageBox.Show(
                        "Wykryto zapisane indywidualne ustawienia (.labek) dla poszczególnych zdjęć.\n\nKliknij TAK, aby użyć indywidualnych korekt (.labek) każdego zdjęcia.\nKliknij NIE, aby zastosować aktualny zestaw suwaków jednakowo do całej serii.",
                        "Eksport serii – tryb ustawień",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question);
                    if (modeRes == MessageBoxResult.Cancel) return;
                    usePerPhotoSidecar = modeRes == MessageBoxResult.Yes;
                }

                int maxSide = GetExportMaxSidePx();
                int jpegQ = (int)(SliderJpegQ?.Value ?? 95);
                int count = 0;
                TxtStatus.Text = $"Rozpoczynanie eksportu wsadowego {itemsToExport.Count} plików...";

                foreach (var img in itemsToExport)
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(img.FilePath);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();

                        EditParameters pToUse = activeParams;
                        if (usePerPhotoSidecar)
                        {
                            var sc = TryLoadSidecar(img.FilePath);
                            pToUse = sc?.Parameters ?? new EditParameters();
                            pToUse.IsSplitCompare = false;
                            pToUse.ShowClipping = false;
                        }

                        var rendered = ImageProcessor.ApplyAdjustments(bmp, pToUse);
                        rendered = ImageProcessor.ResizeIfNeeded(rendered, maxSide);
                        string outName = $"{System.IO.Path.GetFileNameWithoutExtension(img.FileName)}_lab.jpg";
                        string outPath = System.IO.Path.Combine(targetDir, outName);

                        ImageProcessor.SaveToFile(rendered, outPath, jpegQ, embedSRGB);
                        count++;
                    }
                    catch { }
                }

                TxtStatus.Text = $"Zakończono eksport serii: {count} plików w {targetDir} (sRGB)";
                MessageBox.Show($"Pomyślnie przetworzono i wyeksportowano {count} zdjęć z profilami sRGB!\n\nFolder:\n{targetDir}",
                                "Eksport serii zakończony", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        #endregion
    }
}
