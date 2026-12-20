# Capture (Windows)

<p align="center"><img src="assets/capture.png" alt="Capture-Logo: ein schlichter Scanner mit Scanlinie" width="180"></p>

Lokales Windows-Desktop-Tool für Scroll-Screenshots (PowerShell, Browser, AWS-Konsole, klassische Desktop-Apps), entwickelt mit **C#**, **.NET 11** und **WinUI 3**.

## Download für Windows

Um die App herunterzuladen, drücke [hier](https://github.com/mtrv21/Capture/releases/latest/download/Capture-Setup-1.0.0-Windows-x64.exe). Der Installer wird direkt heruntergeladen. Starte danach das Setup. Capture wird im Benutzerprofil installiert und erscheint im Startmenü und in der Windows-Suche. Eine Desktopverknüpfung kann während des Setups optional erstellt werden. Die .NET-Laufzeit und das Windows App SDK sind im Installer enthalten; es muss nichts separat heruntergeladen oder installiert werden. Unterstützt werden Windows 10 (ab Build 19041) und Windows 11 (x64).

## Motivation und Produktziele

Ich habe Capture angefangen, weil mich das ständige Erstellen von Screenshots für meine Aufgaben genervt hat. Bei langen Inhalten in PowerShell, AWS, Webseiten und anderen Apps musste ich immer wieder scrollen und viele einzelne Bilder machen. Dabei habe ich mehr als einmal einen wichtigen Abschnitt vergessen. Danach alles zusammenzusuchen und abzugeben war mühsam.

Die ersten Ergebnisse waren auch nicht das, was ich wollte: Die Bilder wirkten wie mehrere Screenshots, die einfach untereinandergeklebt wurden. Manchmal startete die Aufnahme direkt, obwohl ich zuerst den Bereich auswählen wollte. Andere Apps, zum Beispiel Copilot Chat, wurden nicht erkannt. Ich wollte selbst bestimmen können, was aufgenommen wird, und dann in Ruhe starten – entweder Capture scrollt für mich oder ich scrolle selbst.

Auch die Oberfläche hat mich gestört. Beschriftungen waren zu klein, manche Knöpfe schwer zu verstehen und die Vorschau sass nicht so, wie ich es erwartet hatte. Bei einem Monitor durfte ausserdem das Aufnahme-Menü nicht im fertigen Screenshot auftauchen. Genau solche Dinge habe ich beim Testen immer wieder bemängelt und verbessert.

Mein Ziel war eine einfache App, die den ganzen Inhalt möglichst sauber in einem langen Bild erfasst. Danach soll ich das ganze Bild abgeben oder nur die wichtigen Stellen ausschneiden können. Capture soll mit möglichst vielen Apps funktionieren und mit möglichst wenigen Klicks auskommen. Bei der Umsetzung habe ich auch darauf geachtet, den Code übersichtlich aufzubauen, damit ich ihn später besser verstehen und erweitern kann.

## Was ich bei der Entwicklung angewendet habe

Bei Capture konnte ich bereits Gelerntes praktisch anwenden. Ich habe das Problem zuerst in konkrete Anforderungen und User Stories übersetzt: Ich möchte das Ziel und den Aufnahmebereich selbst wählen, den Start kontrollieren, manuell oder automatisch scrollen und am Ende ein zusammenhängendes Bild oder einen Ausschnitt davon erhalten.

Benutzerfreundlichkeit war dabei ein wichtiges Ziel. Die Beschriftungen sollen verständlich sein, wichtige Funktionen gut erreichbar und der Ablauf möglichst einfach. Deshalb habe ich Capture wiederholt selbst benutzt und konkrete Probleme festgehalten – zum Beispiel abgeschnittene Bereiche, schwer lesbare Knöpfe, störende Aufnahme-Menüs oder Unterschiede zwischen Apps und Displays. Daraus sind schrittweise Verbesserungen entstanden.

Ich habe auch auf Clean Code und eine klare Aufteilung geachtet: Die plattformunabhängige Aufnahme- und Bildzusammensetzung liegt getrennt von den Windows-Funktionen und der Oberfläche. So kann ich die einzelnen Teile leichter verstehen, ändern und prüfen.

Für grössere Anpassungen nutze ich eigene Git-Branches. Dort kann ich Änderungen getrennt entwickeln und überprüfen, bevor sie mit dem übrigen Stand zusammengeführt werden. Das hilft mir, den Entwicklungsverlauf nachvollziehbar zu halten und Änderungen gezielter zu testen.

Für zentrale Teile habe ich Unit-Tests eingesetzt. Sie prüfen zum Beispiel, ob mehrere überlappende Aufnahmen korrekt zu einem langen Bild zusammengesetzt werden, ob fixierte Kopf- und Fussbereiche berücksichtigt werden und ob der PDF-Export die erwarteten Seiten erzeugt. So kann ich wichtige Funktionen nach Änderungen erneut prüfen.

Ein Test auf einem weiteren Gerät hat mir ausserdem gezeigt, dass Display-Skalierung und das Verhalten einzelner Apps das Ergebnis beeinflussen können. Deshalb verwendet das automatische Scrollen auf hochauflösenden Fenstern kleinere Schritte und wartet nach dem Scrollen auf ein ruhigeres Bild, bevor der nächste Abschnitt zusammengesetzt wird. Während der Aufnahme bewegt Capture den Mauszeiger aus dem Listenbereich und stellt seine ursprüngliche Position danach wieder her, sofern er nicht manuell bewegt wurde. Je nach App kann die automatische Aufnahme trotzdem unterschiedlich reagieren; dafür gibt es weiterhin den manuellen Modus.

## Bedienung und Datenschutz

Capture verarbeitet die Aufnahme lokal auf dem Gerät. Screenshots werden nicht an einen Cloud-Dienst übertragen. Die App klickt nicht in der Ziel-App und gibt dort keinen Text ein; beim automatischen Aufnehmen sendet sie Scroll-Ereignisse. Die fertige Aufnahme kann als PNG, optional als JPEG oder PDF gespeichert werden. Einzelne Bereiche lassen sich ausschneiden, kopieren oder separat speichern.

## Open Source

Der Quellcode ist öffentlich einsehbar. Eine Lizenzdatei ist aktuell noch nicht enthalten; das Repository steht deshalb noch nicht unter einer Open-Source-Lizenz.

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
  - `CaptureOverlayExclusion.cs` – blendet das Aufnahme-Menü bei unterstützten Windows-Aufnahmen aus, damit es nicht im eigenen Screenshot landet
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
dotnet publish src\ScrollCapture.App\ScrollCapture.App.csproj -c Release -r win-x64 --self-contained true -m:1 -p:WindowsAppSDKSelfContained=true -p:DebugType=None -p:DebugSymbols=false -o artifacts\Capture-1.0.0-standalone
```

### Windows-Installer erstellen

Nach dem Publish erstellt Inno Setup aus dem selbstständigen Ausgabeordner eine Setup-Datei. Inno Setup 6 muss dafür nur auf dem Entwicklungs-PC installiert sein:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

Der Installer wird unter `artifacts\Capture-Setup-1.0.0-Windows-x64.exe` erstellt. Er installiert Capture pro Benutzer, legt eine Startmenü-Verknüpfung an und bietet optional eine Desktop-Verknüpfung an. Nutzer benötigen keine separate .NET- oder Windows App SDK-Installation.

### Starten

Der Installer legt die App samt .NET-Laufzeit und Windows App SDK im Benutzerprofil ab und erstellt einen Startmenü-Eintrag.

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
