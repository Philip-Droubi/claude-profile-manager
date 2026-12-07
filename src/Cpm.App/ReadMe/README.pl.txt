Profile Manager for Claude
==========================

Zarządzaj wszystkimi kontami Claude na jednym komputerze. Otwieraj właściwe konto, chroń lokalne sesje,
przenoś je na nowy komputer i odzyskuj miejsce, które Claude niepotrzebnie zajmuje. Każda zmiana wymaga
potwierdzenia.

Nieoficjalna aplikacja opracowana niezależnie od firmy Anthropic.


Funkcje aplikacji
-----------------
- Profile: każdy profil ma osobną instancję Claude Desktop z własnym kontem, rozmowami, sesjami i
  ustawieniami. Możesz dodawać i usuwać profile oraz zmieniać ich nazwy i kolory. Każdy profil ma skrót
  na pulpicie i w menu Start („Claude <nazwa>”).
- Sesje: przeglądaj lokalne sesje Claude Code ze wszystkich profili, zarówno z karty Code, jak i z
  terminala. Możesz sprawdzić, które sesje Claude wkrótce usunie po upływie okresu przechowywania,
  otwierać je, eksportować lub tworzyć ich kopie zapasowe.
- Kopie zapasowe i przenoszenie: zapisz profile lub pojedyncze sesje w jednym pliku .cpm, opcjonalnie
  chronionym hasłem. Możesz odtworzyć kopię jako nowy profil, w istniejącym profilu lub zastąpić nią
  profil. Funkcja przenoszenia na inny komputer pakuje profile do archiwum i rozpakowuje je na nowym
  komputerze, nawet jeśli nazwa użytkownika lub litery dysków są inne.
- Czyszczenie: sprawdź miejsce zajmowane przez pamięć podręczną, dzienniki, stare wersje i stare sesje
  Claude. Zaznacz elementy do usunięcia.
- Diagnostyka: sprawdź instalację Claude, skróty, sesje zapisane w niewłaściwym folderze oraz sesje,
  które Claude wkrótce usunie. Gdy można usunąć problem, pojawia się przycisk Napraw. Skopiowany raport
  nie zawiera ścieżki folderu domowego, adresów e-mail ani nazwy użytkownika.


Ochrona danych
--------------
- Aplikacja nigdy nie odczytuje tokenów logowania ani haseł. Dane logowania trafiają wyłącznie do pełnej
  kopii dla tego komputera, która wymaga hasła.
- Aplikacja nigdy nie usuwa ani nie przenosi folderów profilu głównego.
- Usunięte profile i sesje trafiają do kwarantanny na 7 dni, w ciągu których można je odzyskać. Dotyczy
  to także niektórych czyszczonych elementów: pozostałości usuniętych profili, starych programów
  uruchamiających, starych folderów kopii zapasowych i starych sesji. Pamięć podręczna, dzienniki, pliki
  tymczasowe, stare wersje Claude Code, stara historia cofania zmian i stare automatyczne kopie zapasowe
  są usuwane natychmiast. Każdy wiersz w sekcji czyszczenia informuje, co się stanie. Aby wcześniej
  opróżnić kwarantannę na stałe, wybierz usunięte elementy zachowane do odzyskania i wpisz ich liczbę.
- Gdy Claude jest otwarty dla danego profilu, aplikacja nie zmienia danych tego profilu. Można wtedy
  usunąć jedynie stare pliki dziennika. Najpierw zamknij Claude przyciskiem Zamknij.
- Rozmowy są przechowywane online na Twoim koncie Claude. Aby zachować ich kopię na tym komputerze,
  skorzystaj z oficjalnej funkcji eksportu Claude.


Wymagania
---------
- Windows 10 lub 11 z aplikacją Claude Desktop zainstalowaną z Microsoft Store lub samodzielnego
  instalatora. Przed dodaniem profili uruchom Claude przynajmniej raz.
- Około 200 MB wolnego miejsca na aplikację oraz miejsce na kopie zapasowe.


Pierwsze kroki
--------------
1. Zamknij Claude.
2. Uruchom Profile Manager for Claude. Przy pierwszym uruchomieniu aplikacja znajduje profile, proponuje
   import profili utworzonych starymi skryptami i sugeruje folder kopii zapasowych.
3. Dodaj profil, otwórz go za pomocą skrótu i zaloguj się na konto, z którego ma korzystać.
4. Utwórz pierwszą kopię na karcie „Kopie i przenoszenie”.

Możesz uruchamiać aplikację bezpośrednio z jej folderu lub zainstalować ją dla swojego użytkownika w
sekcji Informacje > Zainstaluj na tym komputerze. Po instalacji skróty działają nawet po przeniesieniu
lub usunięciu pobranego pliku.


Lokalizacja plików
------------------
- Ustawienia, lista profili, historia aktywności i kwarantanna: %LOCALAPPDATA%\ClaudeProfileManager
- Kopie zapasowe: wybrany folder. Domyślnie jest to „Claude Backups” na dysku z wolnym miejscem.
- Pliki każdego profilu pozostają w miejscu, w którym przechowuje je Claude.


Przenoszenie na nowy komputer
-----------------------------
1. Zainstaluj Claude na nowym komputerze, uruchom raz i zamknij.
2. Zainstaluj tę aplikację.
3. Skopiuj plik kopii zapasowej (.cpm) na nowy komputer.
4. Otwórz plik w tej aplikacji. Na karcie „Kopie i przenoszenie” wybierz przeniesienie na inny
   komputer, a następnie rozpakowanie.
5. Zaloguj się do każdego profilu za pomocą używanego wcześniej konta.
6. Przenieś też foldery projektów lub wskaż ich lokalizację podczas rozpakowywania.
Przenoszenie sesji Cowork nie zostało jeszcze przetestowane.


Licencja
--------
Profile Manager for Claude, autor: Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Wolne oprogramowanie o otwartym kodzie źródłowym na licencji GNU
General Public License, wyłącznie w wersji 3, z dodatkowymi warunkami (sekcja 7). Zobacz LICENSE.txt i
NOTICE.txt. „Claude” jest znakiem towarowym firmy Anthropic. Firma Anthropic nie tworzy tej aplikacji,
nie rekomenduje jej ani nie zapewnia jej wsparcia.

Poradnik znajdziesz w sekcji „Porady i pytania”. W sekcji Informacje możesz odzyskać
usunięte kopie zapasowe i sesje przez 7 dni.
