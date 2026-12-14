# Migrationen im Projekt

Diese Übersicht beschreibt, wann der Viewer, seine Updater oder die Build-Werkzeuge vorhandene Installationen, Daten und Einstellungen in ein neues Format übernehmen. Pfade innerhalb eines Datenordners sind relativ zum jeweils aktiven Datenordner angegeben.

## Datenordner und lokale Daten

| Migration | Auslöser und Ergebnis |
| --- | --- |
| Alte Daten neben der ausführbaren Datei | Beim Start erkennt der Viewer unterstützte ältere Installationen. Er bietet die Übernahme in einen eigenen Datenordner an. Er kopiert fehlende Dateien, prüft die Kopien und entfernt nur nachweislich übernommene Originale. Konflikte bleiben erhalten. |
| Daten im macOS-App-Bundle | Beim Start einer älteren Installation können Daten aus `Contents/MacOS` in den aktiven Datenordner übernommen werden. Vorhandene Zieldateien haben Vorrang. |
| Wechsel des Speicherorts | Unter **Einstellungen → Programm → Datenordner** lässt sich der aktive Ordner zwischen dem Programmordner, Dokumente und dem lokalen Benutzerordner verschieben. Der Umzug läuft beim Neustart mit Fortschrittsanzeige. Ein belegtes Ziel wird bei einem normalen Ordnerumzug abgelehnt. Nach erfolgreichem Umzug werden bekannte absolute Pfade zu Plugins und Keys korrigiert, soweit die Dateien am neuen Ort vorliegen. |
| Umbenennung zu NXForge | Beim ersten regulären Start der NXForge-Version wechselt der ausgewählte alte Datenordner zu `NXForge-Data` im selben übergeordneten Ordner. Der bisherige Speicherort bleibt damit erhalten. Existieren bereits mehrere Datenordner, wählt der Benutzer den aktiven Ordner. Ein vorhandener Zielordner wird nicht überschrieben. Nach erfolgreichem Verschieben gibt es den alten Ordnerpfad nicht mehr. Beim Neustart zur Update-Bestätigung wird der alte Pfad noch gebraucht. |
| Einstellungsformat | Der Viewer liest unterstützte ältere WPF- und Avalonia-Einstellungsdateien und schreibt das aktuelle Format in `NxFileViewerFork.settings.json`. Zwei passende alte FTP-URLs für Keys können in einen gemeinsamen Host und URL-Vorlagen umgewandelt werden. |
| Batch-Historie | Ältere Avalonia-JSON-Historien werden in Scan-ZIPs übernommen. Das alte JSON wird erst nach Prüfung der Archive entfernt. Der Viewer kann außerdem ältere WPF-Integritätsberichte einlesen. |
| TitleDB | Alte regionale blawar-Dateien direkt unter `Plugins/TitleDB` ziehen nach `Plugins/TitleDB/blawar/titledb`. Wenn dort schon ein Katalog vorhanden ist, bleibt er aktiv. Die alte Datei wird im Unterordner `legacy` abgelegt. |
| Lokaler Statistikzustand | `UsageStatistics/usage-statistics.json` zieht nach `Plugins/CacheUpdates`. Sind beide Zustandsdateien vorhanden, bleibt beim Umzug die zuletzt geänderte erhalten. Der Viewer entfernt den alten Sperrpfad und den alten Ordner, sobald dieser leer ist. |
| Verwaltete Plugins | Der Startdialog erkennt alte Versionsordner und Zeigerdateien. Er übernimmt unterstützte Plugins in feste `active`-Ordner, registriert sie in `Plugins/plugin-versions.json` und archiviert frühere Versionen als ZIP. Manuell konfigurierte externe Installationen bleiben erhalten. |
| Alte Update-Sicherungen | Abgeschlossene Update-Vorgänge können aus dem alten `Updates`-Ordner neben dem Programm in den aktiven Datenordner wechseln. Alte ausführbare Dateien und App-Bundles werden für die Aufbewahrung als ZIP archiviert. Offene oder fehlgeschlagene Vorgänge gehören nicht zu den abgeschlossenen Sicherungen. |

[Speicherorte und Datenumzug](Installation.md#where-the-viewer-stores-data) · [Batch-Historie](Batch-history.md) · [Updates und Sicherungen](Application-updates.md)

## Programm- und Paketwechsel

| Migration | Auslöser und Ergebnis |
| --- | --- |
| Ältere Windows-Installation zum Fork | Der Windows-Übergangsupdater kann kompatible Altinstallationen zur Fork-Version führen. Er übernimmt die alte Einstellungsdatei unter dem neuen Namen und verschiebt bekannte Verzeichnisse für TitleDB, Update-Cache und Firmware-Hashes in die Plugins-Struktur. Belegte Dateien bleiben am bisherigen Ort. Die Veröffentlichung passender Übergangspakete hängt von den Release-Einstellungen ab. |
| WPF und frühe Avalonia-Paketnamen | Die Release-Matrix kann ältere ZIP-Namen und Manifestvarianten bereitstellen. Dadurch finden unterstützte ältere Updater ein passendes Paket. Die Übernahme ihrer lokalen Einstellungen erfolgt separat beim Start des Viewers. |
| Linux-Binary zu AppImage und macOS-Binary zu `.app` | Bei einem Update einer unterstützten portablen Installation mit eigenem Datenordner bevorzugt der Updater das passende native Paket. Er installiert es neben dem bisherigen Programm. Die alte Binary wird gesichert und erst nach erfolgreichem Start entfernt. Ohne passendes natives Paket bleibt das portable ZIP verfügbar, sofern es veröffentlicht wurde. |
| Windows x86 zu x64 | Auf x64-Windows bevorzugt der Updater für eine x86-Installation das passende x64-Paket des gewählten Releases. Vor dem Wechsel fragt er nach Bestätigung. Für den Architekturwechsel bevorzugt er gebündeltes .NET. |
| System-.NET zu gebündeltem .NET | Bei einer `without-net`-Installation kann der Updater auf `with-net` wechseln, wenn im gewählten Release keine passende Variante ohne Laufzeit verfügbar ist. Der Updater prüft dabei Betriebssystem und Architektur. |
| NxFileViewer Fork 4.2.1 zu NXForge 1.0.0 | Der vorbereitete Updater erkennt die neue Reihe anhand des Release-Tags `nxforge-v1.0.0`, auch wenn die sichtbare Versionsnummer niedriger ist. NXForge vergleicht seine Updates innerhalb der neuen Reihe. Der Datenordnerwechsel läuft anschließend beim regulären Start. |

[Unterstützte Updatepfade und Release-Kompatibilität](Application-updates.md) · [Vorbereitung des Namenswechsels](Development.md#development-versions-and-local-test-copies)

Bei einem bestätigten Programmupdate werden Verknüpfungen und Registrierungen auf die neue Installation umgestellt, wenn ihr Ziel zur alten Installation gehört. Unter Linux werden die bisherigen Starter und MIME-Zuordnungen auf `NXForge.desktop` umgestellt. GNOME-Favoriten werden ebenfalls angepasst. Für andere Oberflächen bleiben die bisherigen IDs als ausgeblendete Starter mit dem aktuellen Programmziel verfügbar. Unter macOS wird die neue `.app` bei Launch Services registriert. Vorhandene Zuordnungen zur Bundle-ID bleiben erhalten.

Die Update-ZIPs behalten die mit 4.2.1 kompatiblen Namen. Nach dessen Startbestätigung startet NXForge die Kopie unter `NXForge.exe`, `NXForge.app` oder `NXForge.AppImage`. Erst wenn die neue Kopie gestartet ist und die Integrationen umgestellt sind, wird die bisherige Programmdatei entfernt. Ein bereits belegter Zielname wird nicht überschrieben.

## Konfiguration, Updatequellen und Webdienst

| Migration | Auslöser und Ergebnis |
| --- | --- |
| Publish-Profile | Beim Lesen einer alten `publish.ps1.conf` mit Schema 1 übernimmt das Skript die Einstellungen in das Schema 2 mit Profilen. Das bisherige Profil bleibt als `Standard` erhalten. Eine gespeicherte Konfiguration verwendet anschließend das Profilformat. |
| Updatequellen des älteren Windows-Updaters | Ein verifiziertes Paket kann neue Quellen und deren Optionen mitgeben. Eine erfolgreiche Installation speichert sie in `NxFileViewerFork.update-state.json`. Damit kann ein Übergangsrelease die bisherige und die künftige Quelle bekannt machen. |
| Dateimigrationen im Windows-Paketmanifest | `Migrations` unterstützt versionierte `MoveFile`- und `MoveDirectory`-Regeln. Der kompatible Installer führt passende Regeln bei einer tatsächlichen Aktualisierung aus und merkt sich erfolgreich abgeschlossene IDs. Das ausgelieferte Manifest enthält derzeit keine aktiven Regeln. |
| Feedback-Datenbank | Das Web-Backend initialisiert das aktuelle Schema für neue SQLite- und MariaDB-Datenbanken. Ältere Testdatenbanken benötigen bei einer Übernahme einen manuellen Umzug. Die frühere Export- und Migrationsautomatik ist entfernt. |

[Publish-Konfiguration](Development.md) · [Paketmanifest und Updatequellen](../src/config/Update-sources.md) · [Feedback-Datenbank](../tools/feedback/README.md#neue-datenbank-initialisieren)
