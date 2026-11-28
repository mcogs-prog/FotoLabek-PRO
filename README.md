# 📷 Foto labek PRO v4.0.0

Lekka, niezależna ciemnia fotograficzna dla Windows 11 / 10 (64-bit, WPF / .NET 8), stworzona w **OGŚ Studio (mcogś & Gemini)**.

## ✨ Główne możliwości
- **30 wbudowanych presetów** (w tym 6-profilowa kolekcja **Podlasie & Natura**) + inteligentne automaty AI + własne presety użytkownika.
- **Obsługa 3D LUT (`.cube`)** z interpolacją trójliniową i płynną regulacją krycia (0–100%).
- **Punktowy retusz plamek (`Spot Heal`)** – szybkie usuwanie paprochów matrycy i drobnych skaz jednym kliknięciem.
- **Silnik detalu i światła**: wielowątkowe wyostrzanie (`Unsharp Mask`), lokalny mikrokontrast (`Clarity`), redukcja szumów (`Noise Reduction`) oraz usuwanie zamglenia (`Dehaze`).
- **Filtry lokalne**: Gradient połówkowy (ND) oraz Filtr radialny (Spotlight).
- **Narzędzia precyzyjne**: interaktywne krzywe RGB, pipeta balansu bieli (`WB`), ostrzeganie o przepałach (`J`), własny Split Toning, korekcja perspektywy pionowej i interaktywne kadrowanie myszką (*Rule of Thirds*).
- **Niedestrukcyjny workflow**: automatyczny zapis indywidualnych ustawień każdego zdjęcia w plikach bocznych `.labek`, historia Cofnij/Ponów (40 kroków), flagowanie kadrów (`P`) i eksport serii (Batch) z profilem **sRGB ICC**, skalowaniem i regulacją jakości JPEG.
- **Skaner i oprawa**: bezpośrednie skanowanie z urządzeń WIA, ramki passe-partout oraz tekstowy i graficzny znak wodny (Logo PNG).
- **🛡️ Tarcza Bezpieczeństwa OGŚ**: weryfikacja sygnatur binarnych (*magic bytes*) wczytywanych plików, blokada podejrzanych nagłówków i opcja usuwania wrażliwych metadanych EXIF/GPS przy eksporcie.
- **Wielojęzyczność i personalizacja**: interfejs w 4 językach (**PL / EN / DE / LT**), motyw Ciemny / Jasny oraz trwałe zapamiętywanie ustawień między sesjami.

## ⌨️ Najważniejsze skróty klawiszowe
| Skrót | Funkcja |
| :--- | :--- |
| `Spacja` (przytrzymanie) | Podgląd surowego oryginału |
| `J` | Ostrzeganie o przepałach bieli i czerni |
| `P` | Oznaczenie zdjęcia gwiazdką (★) |
| `F11` | Podgląd pełnoekranowy |
| `Ctrl + Z` / `Ctrl + Y` | Cofnij / Ponów |
| `Ctrl + C` / `Ctrl + V` | Kopiuj / Wklej ustawienia korekcji |
| `Ctrl + S` | Zapisz jako... |
| `Strzałki ← / →` | Nawigacja po taśmie miniatur |

## 🛠️ Budowanie ze źródeł (Windows 11 x64)
Wymagania: **.NET 8 SDK** oraz opcjonalnie **Inno Setup 7** (do wygenerowania instalatora `.exe`).

```powershell
Unblock-File .\build.ps1
powershell -ExecutionPolicy Bypass -File .\build.ps1
