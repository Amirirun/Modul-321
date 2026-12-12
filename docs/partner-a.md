# AuthService, MenuService und Integration

AuthService prüft drei konfigurierte Demo-Konten und stellt signierte JWTs aus. MenuService prüft das Token für Schreibzugriffe und speichert Menüs mit SQLite. Nginx legt pro Anfrage eine Correlation-ID fest. Der OrderService kann Menüs direkt über das Compose-Netz abfragen.

## Start

Kopiere .env.example nach .env. Setze einen zufälligen JWT-Schlüssel mit mindestens 32 ASCII-Zeichen, drei verschiedene Demo-Passwörter und ein RabbitMQ-Passwort. Starte Docker Desktop und führe docker compose up --build aus. Das Gateway ist unter http://localhost:8080 verfügbar.

Die Basiskonfiguration startet AuthService, MenuService, RabbitMQ und Nginx. OrderService und EventLogService werden mit Navids Branch ergänzt. Das Gateway enthält die spätere Order-Route bereits. Es gibt keine öffentliche Route zum Eventlog.

## Prüfen

Rufe GET /api/menus ohne Token auf. Melde dich über POST /api/auth/login an und prüfe POST /api/menus mit Admin-Token (201), User-Token (403) und ohne Token (401). Teste einen leeren Namen und einen Preis von 0 (400). Rufe das erstellte Menü nach einem Neustart erneut ab. Verwende für den HTTP-Body eines Menüs die Felder name und priceCents.

## Ausgeführte Prüfungen

Der lokale .NET-10-Build war erfolgreich (0 Warnungen, 0 Fehler). HTTP-Tests mit beiden laufenden Prozessen und einer SQLite-Datei bestätigten die Health-Endpunkte, drei gültige Anmeldungen, Ablehnung eines falschen Passworts, öffentliches Lesen, 401/403 beim unerlaubten Schreiben, 400 bei ungültigen Menüdaten, Menüerstellung und Persistenz nach Neustart des MenuService. Docker- und Gesamtsystemtests stehen aus.
