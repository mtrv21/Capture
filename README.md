# Capture (Windows)

<p align="center"><img src="assets/capture.png" alt="Capture-Logo: ein schlichter Scanner mit Scanlinie" width="180"></p>

Lokales Windows-Desktop-Tool für Scroll-Screenshots (PowerShell, Browser, AWS-Konsole, klassische Desktop-Apps), entwickelt mit **C#**, **.NET 11** und **WinUI 3**.

## Download für Windows

Die aktuelle Windows-Version gibt es auf der [GitHub-Releases-Seite](https://github.com/mtrv21/Capture/releases/latest). Für die normale Installation lade `Capture-Setup-...-Windows-x64.exe` herunter und starte das Setup. Capture wird im Benutzerprofil installiert und erscheint danach im Startmenü und in der Windows-Suche. Eine Desktopverknüpfung kann während des Setups optional erstellt werden. Die .NET-Laufzeit und das Windows App SDK sind im Installer enthalten; es muss nichts separat heruntergeladen oder installiert werden. Unterstützt werden Windows 10 (ab Build 19041) und Windows 11 (x64).

Das ZIP-Paket ist weiterhin als portable Variante verfügbar: vollständig entpacken und `Capture.exe` starten.

## Motivation und Produktziele

Capture lÃ¶st das Problem, lange Inhalte aus PowerShell, AWS, Webseiten und Desktop-Apps vollstÃ¤ndig zu dokumentieren. Einzelne Screenshots kÃ¶nnen wichtige Stellen auslassen und sind mÃ¼hsam zusammenzusetzen. Capture erstellt daraus eine lange Aufnahme und kann einzelne Ausschnitte speichern.

Capture fasst scrollbare Inhalte aus verschiedenen Apps und Webseiten in einer langen Aufnahme zusammen. Das Gesamtbild kann weitergegeben oder in einzelne Ausschnitte unterteilt und exportiert werden.

Bei der Entwicklung standen ZuverlÃ¤ssigkeit, FlexibilitÃ¤t, Benutzerfreundlichkeit und wartbarer Code im Vordergrund.

- **Zuverlässigkeit:** Der ganze relevante Inhalt soll in einer fortlaufenden Aufnahme landen, damit wichtige Abschnitte nicht zwischen vielen Einzelbildern verloren gehen.
- **Flexibilität:** Ein Fenster oder ein frei gewählter Bildschirmbereich soll aufgenommen werden können. Manuelles Scrollen und automatisches Scrollen sollen möglich sein.
- **Saubere Ergebnisse:** Das Aufnahme-Menü soll nicht im fertigen Screenshot auftauchen, auch nicht bei der Nutzung mit nur einem Monitor. Die Vorschau bietet Zoom, Ausschnittauswahl und gängige Exportwege.
- **Benutzerfreundlichkeit:** Die Schritte sollen verständlich sein, Schaltflächen lesbar bleiben, unnötige Kopfzeilen keinen Platz wegnehmen und die Vorschau übersichtlich mittig erscheinen.
- **Wartbarkeit:** Der Code ist in klar abgegrenzte Bereiche aufgeteilt. PlattformunabhÃ¤ngiger Kern, Windows-Funktionen und OberflÃ¤che haben getrennte ZustÃ¤ndigkeiten.

Capture wurde anhand praktischer Nutzungsszenarien verbessert. Dazu zÃ¤hlen Stitching-QualitÃ¤t, Bereichsauswahl, Aufnahmeablauf, eine lesbare OberflÃ¤che, zentrierte Vorschau und das Ausblenden des Aufnahme-MenÃ¼s bei Ein-Monitor-Aufnahmen.

## Open Source

Der Quellcode ist Ã¶ffentlich einsehbar.

## Architektur

Die Lösung ist bewusst plattformgetrennt aufgebaut, damit macOS später ergänzt werden kann:

- **`src/ScrollCapture.Core`** (`net11.0`, plattformunabhängig):
  - `Models/` (`RawImage`, `CaptureTarget`, `WindowInfo`, `PixelRect`)
  - `Abstractions/` (`IWindowEnumerator`, `IScreenCapturer`, `IScrollController`, `IClipboardService`, `IImageCodec`)
  - `Stitching/ImageStitcher.cs` – inkrementelle Bildzusammensetzung mit Überlappungserkennung, Scrollbar-Ausblendung und automatischer Erkennung von fixierten Headern/Footern (z. B. AWS-Konsole)
  - `Capture/ScrollCaptureSession.cs` – Steuerung für **manuelle** und **automatische** Scroll-Aufnahme inkl. Pause, Fortsetzen, Abbrechen und Früherkennung nicht reagierender Fenster
  - `Export/PdfExporter.cs` – abhängigkeitsfreier PDF-Export (mehrseitiges A4-PDF oder einzelne lange Seite)
  - `Localization/AppStrings.cs` – Zweisprachigkeit (**Deutsch / Englisch**)
- **`src/ScrollCapture.Platform.Windows`** (`net11.0-windows10.0.22621.0`):
  - `Win32WindowEnumerator.cs` – Fenstererkennung (`EnumWindows`, `DwmGetWindowAttribute`), UI-Automation-Erkennung von Scroll-Bereichen (`IUIAutomation`) und UIPI-Admin-Prüfung
  - `Win32ScreenCapturer.cs` – native GDI-Bildschirmaufnahme (`BitBlt` + `CreateDIBSection`) in Originalauflösung (Per-Monitor-DPI-aware)
  - `Win32ScrollController.cs` – sicheres Scrollen via `SendInput` (`MOUSEEVENTF_WHEEL`) ohne Klicks oder Eingaben in der Ziel-App
  - `Win32RegionSelector.cs` – Vollbild-Overlay für frei wählbare rechteckige Bildschirmbereiche
  - `Win32ClipboardService.cs` & `WinRtImageCodec.cs` – PNG (Standard), optionales JPEG und Zwischenablage (`PNG` + `CF_DIB`)
- **`src/ScrollCapture.App`** (`WinUI 3`, `WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`):
  - Moderne WinUI-3-Oberfläche mit Mica-Hintergrund, Live-Vorschau, Zoom (An Breite anpassen / 100 %), rechteckiger Ausschnittauswahl und Tastaturkürzeln.

## Bauen und Starten

### Voraussetzungen (Laufzeit & Build)

- **Windows 10 (ab 19041) oder Windows 11 (x64)**
- **.NET 11 SDK** zum Bauen (Version `11.0.100` oder neuer)
- **Windows App SDK 1.7**: Wird durch `WindowsAppSDKSelfContained=true` direkt in den Ausgabeordner mitgeliefert — es ist **keine** separate MSIX-Installation nötig.
- **Inno Setup 6** zum Erstellen des Windows-Installers. Nutzerinnen und Nutzer müssen Inno Setup nicht installieren.

### Bauen

```powershell
dotnet publish src\ScrollCapture.App\ScrollCapture.App.csproj -c Release -r win-x64 --self-contained true -m:1 -p:WindowsAppSDKSelfContained=true -o artifacts\Capture-1.0.0-standalone
```

### Windows-Installer erstellen

Nach dem Publish erstellt Inno Setup aus dem selbstständigen Ausgabeordner eine Setup-Datei. Inno Setup 6 muss dafür nur auf dem Entwicklungs-PC installiert sein:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

Der Installer wird unter `artifacts\Capture-Setup-1.0.0-Windows-x64.exe` erstellt. Er installiert Capture pro Benutzer, legt eine Startmenü-Verknüpfung an und bietet optional eine Desktop-Verknüpfung an. Nutzer benötigen keine separate .NET- oder Windows App SDK-Installation.

### Starten

Der Installer legt die App samt .NET-Laufzeit und Windows App SDK im Benutzerprofil ab und erstellt einen Startmenü-Eintrag. Die portable ZIP-Variante enthält ebenfalls alle Laufzeitdateien und kann ohne Installation gestartet werden.

Beim lokalen Bauen wird die Anwendung direkt aus dem Ausgabeordner gestartet:

```powershell
.\src\ScrollCapture.App\bin\Release\net11.0-windows10.0.22621.0\win-x64\Capture.exe
```

### Unit-Tests ausführen

```powershell
dotnet run --project tests\ScrollCapture.Core.Tests\ScrollCapture.Core.Tests.csproj
```

## Kurzanleitung

1. **Ziel wählen**:
   - Geöffnetes Fenster aus der Liste wählen (optional mit **Scroll-Bereich im Fenster erkennen** eingrenzen), **oder**
   - Mit **Bereich auf Bildschirm wählen (`Strg+R`)** ein beliebiges Rechteck aufziehen (`Esc`/Rechtsklick bricht ab).
2. **Aufnahme starten**:
   - **Manuelle Scroll-Aufnahme (`Strg+M`)**: Selbst im Zielfenster scrollen; Capture erfasst und verbindet neue Abschnitte automatisch. Mit **Beenden (`F9`)** abschließen.
   - **Automatische Scroll-Aufnahme (`Strg+A`)**: Capture scrollt schrittweise nach unten. Reagiert eine App nicht (z. B. geschütztes Fenster oder spezieller Container), wird dies früh erkannt und direkt die manuelle Aufnahme angeboten.
3. **Prüfen, Ausschneiden & Exportieren**:
   - Das gesamte lange Bild in der Vorschau prüfen (An Breite anpassen oder 100 %).
   - Optional mit der Maus einen rechteckigen Ausschnitt aufziehen und **Ausschnitt kopieren** oder **als PNG speichern**.
   - Standard-Export: **Ganzes Bild als PNG (`Strg+S`)** oder **Kopieren (`Strg+C`)**.
   - Zusätzliche Optionen: **PDF (Mehrseitig A4)** (empfohlen für sehr lange Bilder), **PDF (Eine lange Seite)** und **JPEG (Optional)**.
