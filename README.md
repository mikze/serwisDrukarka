# serwisDrukarka

Webowa aplikacja do udostępniania drukarki sieciowej: upload dokumentów (PDF, Word, Excel, PowerPoint, obrazy) i wydruk z wyborem liczby kopii.

- **Backend:** ASP.NET Core (.NET 8), `backend/PrintShare`
- **Frontend:** React + Vite + TypeScript, `frontend`
- **Drukowanie:** LibreOffice (konwersja do PDF), Ghostscript (`pxlmono`, PCL XL), wysyłka surowo na port 9100 drukarki
- **Konta:** administrator (konfiguracja) tworzy konta z limitami liczby plików, rozmiaru pliku i daty ważności

## Konfiguracja

Hasło administratora **nie jest w repozytorium**. Ustaw zmienną środowiskową:

```
PrintShare__AdminPassword=<hasło>
```

Na serwerze trzymana jest w `~/apps/zdalne-drukowanie/secrets.env` (uprawnienia 600), z którego skrypt wdrożenia ładuje ją przed startem.

Ustawienia drukarki i limitów są w `backend/PrintShare/appsettings.json` (sekcja `PrintShare`).

## Uruchomienie lokalnie

```
cd frontend && npm install && npm run build   # wynik trafia do backend/PrintShare/wwwroot
cd ../backend/PrintShare && PrintShare__AdminPassword=test dotnet run
```

Aplikacja nasłuchuje na porcie 8090.

## Wdrożenie

```
bash deploy/deploy.sh
```

Skrypt buduje frontend i backend lokalnie, a na serwer wysyła gotową publikację (`publish/`). Dane (`publish/data`) nie są nadpisywane.

Wymagania serwera: .NET 8 runtime, LibreOffice, Ghostscript, dostęp do drukarki po porcie 9100.
