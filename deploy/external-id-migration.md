# Migracja graczy: Azure AD B2C → Entra External ID

API rozpoznaje gracza po `users.AzureSub` (= `sub` z B2C = Object ID w B2C). W External ID gracz ma nowe ID,
więc API tłumaczy je z powrotem przez `SGS_EXTERNAL_USER_MAP`. Baza się nie zmienia.
B2C i External ID działają równolegle, stare wersje klienta logują się dalej.

## 1. Portal
1. Entra ID → Zarządzaj dzierżawami → Utwórz → **External**.
2. W nowym katalogu: **Rejestracje aplikacji** → nowa aplikacja `SGSClient`:
   - Uwierzytelnianie → platforma **Aplikacje mobilne i klasyczne** → redirect URI `http://localhost`
   - Uprawnienia interfejsu API → udziel zgody administratora na `openid`, `offline_access`
   - Konfiguracja tokenu → oświadczenie opcjonalne → **ID** → `email` (**bez tego API odrzuci nowych graczy**)
3. **External Identities → User flows** → nowy flow: *Email with password*, atrybut Display Name → dodaj do niego aplikację `SGSClient`.
4. **Metody uwierzytelniania** → włącz **Email OTP** (bez tego nie działa „Nie pamiętam hasła”).
5. Zapisz: nazwę dzierżawy (część przed `.onmicrosoft.com`), Tenant ID, Client ID.

## 2. Konta
1. Backup bazy.
2. Próba na sucho, potem to samo z `-Apply`:
   ```powershell
   ./deploy/migrate-users-to-external-id.ps1 -B2CTenantId <id> -ExternalTenantId <id> -ExternalDomain <nazwa>.onmicrosoft.com
   ```
3. Porównaj prawe strony mapy (po `=`) z bazą. **Każdy gracz z tego zapytania musi być w mapie:**
   ```sql
   SELECT Id, AzureSub, Email, DisplayName FROM users ORDER BY Id;
   ```

## 3. API
1. Wdróż API z tej gałęzi bez nowych zmiennych. Nic się nie powinno zmienić, sprawdź logowanie przez B2C.
2. Dodaj w Portainerze `SGS_EXTERNAL_TENANT`, `SGS_EXTERNAL_TENANT_ID`, `SGS_EXTERNAL_CLIENT_ID`, `SGS_EXTERNAL_USER_MAP` i odtwórz kontener.
3. Wycofanie: usuń te zmienne.

## 4. Klient
1. Najpierw lokalnie. W `appsettings.local.json`, w sekcji `AzureAd`, dopisz:
   ```json
   "ExternalTenantName": "<nazwa>",
   "ExternalTenantId": "<tenant id>",
   "ExternalClientId": "<client id>"
   ```
2. Sprawdź: stare konto (reset hasła → ta sama biblioteka, achievementy, znajomi), nowe konto („Utwórz konto”), czat, wylogowanie.
3. Działa → wydaj klienta z tymi wartościami. Napisz graczom, że przy pierwszym logowaniu muszą kliknąć „Nie pamiętam hasła”.

## 5. Sprzątanie
- Kto założy konto w B2C **po** kroku 2, nie ma go w External ID: tuż przed wydaniem klienta puść skrypt jeszcze raz i podmień mapę.
- B2C usuń dopiero, gdy wszyscy gracze mają nowego klienta. `SGS_EXTERNAL_USER_MAP` **zostaje na stałe**.
- Log `External ID sign-in refused` w API = gracz spoza mapy albo brak claimu `email`.
