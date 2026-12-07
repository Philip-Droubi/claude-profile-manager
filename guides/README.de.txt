Profile Manager for Claude
==========================

Alle Ihre Claude-Konten auf einem Computer, an einem ruhigen Ort. Öffnen Sie das richtige Konto, bewahren Sie Ihre
lokalen Sitzungen sicher auf, ziehen Sie sie auf einen neuen PC um und geben Sie den Speicherplatz frei, den Claude
verschwendet. Nichts ändert sich, bevor Sie bestätigen.

Inoffiziell - nicht von Anthropic erstellt.


Was die App macht
-----------------
- Profile: Jedes Profil ist ein eigenes Claude Desktop mit eigenem Konto, eigenen Chats, Sitzungen und Einstellungen.
  Fügen Sie Profile hinzu, benennen Sie sie um, ändern Sie ihre Farbe oder löschen Sie sie; jedes Profil erhält eine
  Verknüpfung auf dem Desktop und im Startmenü („Claude <Name>“).
- Sitzungen: Listet die lokalen Claude Code-Sitzungen jedes Profils auf (Code-Tab und Terminal), zeigt, welche davon
  Claude wegen seiner Aufbewahrungsfrist bald löscht, und öffnet, exportiert oder sichert sie.
- Sicherung & Umzug: Sichert Profile oder einzelne Sitzungen in einer einzigen .cpm-Datei, auf Wunsch mit einem
  Passwort geschützt. Stellt eine Sicherung als neues Profil, in ein Profil oder anstelle eines Profils wieder her.
  „Auf einen anderen PC umziehen“ packt Ihre Profile und entpackt sie auf dem neuen PC, auch wenn der Benutzername
  oder die Laufwerkbuchstaben abweichen.
- Bereinigen: Misst die Caches, Protokolle, alten Versionen und alten Sitzungen von Claude und gibt frei, was Sie
  anhaken.
- Zustand: Prüft die Installation von Claude, die Verknüpfungen, im falschen Ordner gespeicherte Sitzungen und
  Sitzungen, die Claude bald löscht. Wo es helfen kann, gibt es die Schaltfläche „Beheben“. „Bericht kopieren“ lässt
  Ihren Benutzerordner, E-Mail-Adressen und Ihren Benutzernamen aus.


Was die App nie macht
---------------------
- Sie liest nie Ihre Anmeldetokens oder Passwörter. Anmeldedaten kommen nie in eine Sicherung, außer bei der Option
  „Vollständige Kopie nur für diesen PC“, die ein Passwort braucht.
- Sie löscht oder verschiebt nie die Ordner des Hauptprofils.
- Gelöschte Profile und Sitzungen kommen zuerst 7 Tage in eine Quarantäne, damit sie zurückgeholt werden können,
  ebenso einige bereinigte Elemente (Reste gelöschter Profile, alte Starter, alte Sicherungsordner, alte Sitzungen).
  Andere bereinigte Elemente (Caches, Protokolle, temporäre Dateien, alte Claude Code-Versionen, alter
  Rückgängig-Verlauf, alte automatische Sicherungen) werden sofort gelöscht; jede Zeile in „Bereinigen“ zeigt, was
  für sie gilt. „Gelöschte Elemente zum Rückgängigmachen“ in „Bereinigen“ löscht die Quarantäne schon früher
  endgültig, nachdem Sie eingegeben haben, wie viele Elemente es sind.
- Sie ändert die Daten eines Profils nicht, solange dessen Claude geöffnet ist (dann können nur alte Protokolldateien
  bereinigt werden): Schließen Sie Claude zuerst (die App bietet dafür die Schaltfläche „Schließen“ an).
- Ihre Chats mit Claude werden online in Ihrem Claude-Konto aufbewahrt, nicht auf diesem PC. Um eine Kopie davon zu
  behalten, nutzen Sie den offiziellen Export von Claude.


Voraussetzungen
---------------
- Windows 10 oder 11, mit installiertem Claude Desktop (Microsoft Store oder eigenständige Version). Öffnen Sie
  Claude einmal, bevor Sie Profile hinzufügen.
- Etwa 200 MB freier Speicherplatz für die App und Platz für Ihre Sicherungen.


Erste Schritte
--------------
1. Schließen Sie Claude.
2. Starten Sie Profile Manager for Claude. Beim ersten Start findet die App Ihre Profile, bietet an, mit den alten
   Skripten erstellte Profile zu übernehmen, und schlägt einen Sicherungsordner vor.
3. Fügen Sie ein Profil hinzu, öffnen Sie es über seine Verknüpfung und melden Sie sich mit dem Konto an, das es
   verwenden soll.
4. Erstellen Sie eine erste Sicherung auf der Registerkarte „Sicherung & Umzug“.

Die App kann dort laufen, wo sie liegt, oder für Ihr Benutzerkonto installiert werden („Info“ > „Auf diesem PC
installieren“). Nach der Installation funktionieren die Verknüpfungen weiter, auch wenn Sie die heruntergeladene
Datei verschieben oder löschen.


Wo die App ihre Dateien ablegt
------------------------------
- Einstellungen, die Liste der Profile, der Aktivitätsverlauf und die Quarantäne:
  %LOCALAPPDATA%\ClaudeProfileManager
- Sicherungen: der Ordner, den Sie wählen (standardmäßig „Claude Backups“ auf einem Laufwerk mit genug Platz).
- Die eigenen Dateien jedes Profils bleiben dort, wo Claude sie ablegt.


Umzug auf einen neuen PC
------------------------
1. Auf dem neuen PC: Installieren Sie Claude, öffnen Sie es einmal und schließen Sie es dann.
2. Installieren Sie diese App.
3. Kopieren Sie die Sicherungsdatei (.cpm) auf den neuen PC.
4. Öffnen Sie sie mit dieser App („Sicherung & Umzug“ > „Auf einen anderen PC umziehen“ > „Entpacken“).
5. Melden Sie sich in jedem Profil mit dem Konto an, das es verwendet hat.
6. Bringen Sie Ihre Projektordner mit, oder wählen Sie beim Entpacken, wo sie liegen.
Das Umziehen von Cowork-Sitzungen ist noch nicht getestet.


Lizenz
------
Profile Manager for Claude von Philip Droubi -https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Frei und quelloffen unter der GNU General Public License v3 (nur Version 3), mit
zusätzlichen Bedingungen (Abschnitt 7): siehe LICENSE.txt und NOTICE.txt. „Claude“ ist eine Marke von Anthropic;
diese App wird nicht von Anthropic erstellt, befürwortet oder unterstützt.

Unter „Tipps & FAQ“ finden Sie das Benutzerhandbuch. Unter „Info“ können Sie gelöschte Sicherungen und Sitzungen 7 Tage lang wiederherstellen.
