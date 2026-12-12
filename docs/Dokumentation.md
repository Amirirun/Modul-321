# LunchOrder – Projektdokumentation

**Modul 321 · Amar Jashari und Navid Amiri · 14. Dezember 2026**

## 1. Ausgangslage und Ziel

LunchOrder bildet den Bestellablauf einer Schulkantine ab. Gäste können Menüs einsehen. Angemeldete Benutzer bestellen ein Menü und sehen ihre eigenen Bestellungen. Die Kantinenleitung kann als Admin Menüs erfassen, alle Bestellungen einsehen und eine Bestellung zum Abholen bereit melden. Der Ereignisverlauf macht diese Statuswechsel nachvollziehbar. Das Projekt umfasst eine API für eine lokale Demo. Die Bestellung enthält genau ein Menü. Registrierung, Zahlung und Warenkorb liegen ausserhalb des Projektumfangs.

| Anforderung | Akzeptanzkriterium |
| --- | --- |
| Anmeldung | Gültige Demokonten erhalten ein JWT. Falsche Zugangsdaten ergeben HTTP 401. |
| Menüs | Der Abruf ist öffentlich. Beim Erstellen sind Admin-Rechte sowie ein Name mit 1–100 Zeichen und ein Preis von 1–100000 Rappen erforderlich. |
| Bestellungen | Ein angemeldeter Benutzer bestellt anhand der Menü-ID. Name und Preis stammen aus dem MenuService. |
| Zugriff | Die persönliche Bestellliste filtert nach der Benutzer-ID aus dem Token. Die Gesamtliste und das Bereitstellen erfordern Admin-Rechte. |
| Ereignisse | Pro Zustandswechsel wird ein Ereignis gespeichert. Nach RabbitMQ-Ausfall wird es nachgeliefert. Dieselbe Event-ID wird im Eventlog einmal gespeichert. |
| Betrieb | Docker Compose startet das System. Daten bleiben bei einem normalen Container-Neustart erhalten. Anfragen und Ereignisse lassen sich über eine Correlation-ID zuordnen. |

## 2. Architektur und Datenhaltung

```mermaid
flowchart LR
    C[HTTP-Client] --> N[Nginx]
    N --> A[AuthService]
    N --> M[MenuService]
    N --> O[OrderService]
    O -->|HTTP: Menü abrufen| M
    M --> MD[(Menüs)]
    O --> OD[(Bestellungen und Outbox)]
    O -->|Bestellereignisse| R[RabbitMQ]
    R --> E[EventLogService]
    E --> ED[(Eventlog)]
```

| Komponente | Verantwortung |
| --- | --- |
| Nginx | Gemeinsamer HTTP-Eingang auf dem lokalen Port 8080. Setzt die Correlation-ID und leitet die API-Pfade weiter. |
| AuthService | Prüft drei konfigurierte Demokonten und stellt signierte JWTs aus. |
| MenuService | Verwaltet Menü-ID, Name und Preis. Initialisiert seine SQLite-Datenbank mit einem Beispielmenü. |
| OrderService | Verwaltet Bestellungen und deren Status. Speichert den Menüpreis zum Bestellzeitpunkt und versendet Bestellereignisse aus der Outbox. |
| RabbitMQ | Vermittelt Nachrichten über den Topic-Exchange lunchorder.events. Die Eventlog-Queue abonniert order.*. |
| EventLogService | Prüft, speichert und bestätigt zugestellte Nachrichten. Liefert die neuesten 100 Ereignisse für die lokale Demo auf Port 8083. |

Alle vier Services laufen mit ASP.NET Core auf .NET 10. Die drei Fachdatenbanken liegen in getrennten SQLite-Dateien auf separaten Docker-Volumes. RabbitMQ hat ebenfalls ein eigenes Volume. Ein Service greift auf fremde Daten über eine definierte Schnittstelle zu.

## 3. Schnittstellen und Rollen

| Methode | Pfad | Zugriff |
| --- | --- | --- |
| POST | /api/auth/login | Öffentlich. Eingabe username und password. |
| GET | /api/menus oder /api/menus/{id} | Öffentlich |
| POST | /api/menus | Admin. Eingabe name und priceCents. |
| POST | /api/orders | User oder Admin. Eingabe menuId. |
| GET | /api/orders/my | Angemeldete Benutzer. Eigene Bestellungen. |
| GET | /api/orders | Admin |
| PATCH | /api/orders/{id}/ready | Admin. Ohne Request-Body. |
| GET | /api/events | Lokaler Diagnosezugriff auf Port 8083 |
| GET | /health | Intern pro ASP.NET-Core-Service |

IDs sind GUIDs, Geldbeträge ganze Rappen und Zeitpunkte UTC. Beim Login stellt AuthService ein für 60 Minuten gültiges HS256-Token mit sub, name und role aus. Geschützte Services prüfen die Signatur, den Aussteller, den Empfänger und die Gültigkeit. Authentifizierung bestimmt die Identität. Autorisierung entscheidet, welche Aktionen diese Identität ausführen darf. Fehlende oder ungültige Anmeldung ergibt beim geschützten Zugriff 401, eine fehlende Rolle 403. Ist der MenuService beim Bestellen unerreichbar, antwortet der OrderService mit 503.

## 4. Ablauf und Architekturentscheidungen

1. Der Client meldet sich an und sendet das JWT für die Bestellung mit.
2. Der OrderService ruft Name und Preis des gewählten Menüs direkt beim MenuService ab.
3. SQLite speichert die Bestellung und die Nachricht OrderCreated in einer Transaktion. Die HTTP-Antwort bestätigt die gespeicherte Bestellung.
4. Ein Hintergrunddienst veröffentlicht den Outbox-Eintrag. Bei einem Broker-Ausfall versucht er es mit Wartezeit erneut. Nach der RabbitMQ-Bestätigung markiert er den Eintrag als veröffentlicht.
5. Der EventLogService bestätigt die Nachricht erst nach der Speicherung. Eine eindeutige Event-ID verhindert mehrfaches Speichern. Ungültige Nachrichten werden an die Dead-Letter-Queue weitergeleitet.
6. Der Admin setzt die Bestellung auf Ready. Ein wiederholter Aufruf liefert denselben Zustand. Der Wechsel erzeugt OrderReady.

Der synchrone Menüabruf passt hier, weil der Preis vor dem Speichern bekannt sein muss. Er macht das Anlegen von Bestellungen von der Verfügbarkeit des MenuService abhängig. Der asynchrone Versand entkoppelt Bestellvorgang und Protokollierung. Das Eventlog kann deshalb kurz hinter dem aktuellen Bestellstatus liegen. Die Outbox schliesst die Lücke zwischen gespeicherter Bestellung und noch ausstehendem Versand. Wiederholte Zustellung bleibt möglich, etwa nach einem Absturz zwischen Broker-Bestätigung und lokalem Update. Das Eventlog dient als Audit-Verlauf. Die aktuelle Bestellung stammt aus der Bestelldatenbank.

Ein Monolith wäre für diese kleine Domäne einfacher zu starten und zu überwachen. Das gewählte verteilte System macht Servicegrenzen sowie HTTP- und Nachrichtenkommunikation sichtbar. Die Anwendung bietet gegenüber dem Client weiterhin eine Client-Server-Schnittstelle. Mehr Ressourcen für eine einzelne Instanz wären vertikale Skalierung, zusätzliche Instanzen horizontale Skalierung. Der Prototyp ist für je eine Instanz ausgelegt. Mehrere Publisher-Worker benötigen zusätzliche Koordination und ein passendes Datenbankkonzept. Gateway und Broker sind in der lokalen Architektur einzelne Ausfallpunkte.

## 5. Migrationskonzept für eine bestehende Kantinenanwendung

Das folgende Vorgehen beschreibt einen möglichen Umbau eines angenommenen Monolithen. Der Strangler-Ansatz lenkt Funktionen schrittweise auf neue Services um. Ein Big Bang würde alle Funktionen gemeinsam umschalten und den Parallelbetrieb verkürzen. Beim Strangler-Ansatz lassen sich Teilbereiche separat testen und einzeln zurückschalten. Dafür steigt während der Übergangszeit der Aufwand für Datenabgleich und Routing.

| Etappe | Daten und Umschaltung | Prüfung und Rückfall |
| --- | --- | --- |
| 1. Altsystem erfassen | Schnittstellen, Datensätze und IDs inventarisieren. Backup vor Änderungen erstellen. | Testexport und Wiederherstellung in einer separaten Umgebung prüfen. |
| 2. Menülesezugriffe ablösen | Menüs und Preise importieren. Alte IDs bei Bedarf über eine Zuordnung auf GUIDs abbilden. Schreibzugriffe bleiben bis zur Umschaltung im Altsystem. | Mengen und Preise vergleichen. Bei Abweichung Lesezugriffe zurückleiten. |
| 3. Anmeldung und Bestellungen umstellen | Identitäten und Rollen zuordnen. Bestellschreibzugriffe kurz pausieren, Änderungen nachziehen und den Schreibpfad einmalig umschalten. | Rechte, Bestelldaten und Menüzuordnung prüfen. Bei Rückfall neue Bestellungen sichern und vor erneuter Umschaltung abgleichen. |
| 4. Eventlog aktivieren und Altsystem ablösen | Ereignisse neuer Bestellungen speichern. Historische Daten gemäss vereinbarter Archivierung aufbewahren. | Bestellabläufe und Logs vergleichen. Altsystem bis zur Abnahme lesbar halten. |

Wesentliche Risiken sind falsche ID-Zuordnungen, doppelte Schreibzugriffe und fehlende Daten beim Rückfall. Dagegen helfen Zuordnungstabellen mit Stichproben, ein einziger aktiver Schreibpfad und ein erprobter Abgleich vor dem Rückschalten.

## 6. Tests und Fehlersuche

| Prüfung | Erwartung | Beobachtung |
| --- | --- | --- |
| Build der Solution | Vier Services kompilieren | Erfolgreich ohne Fehler und Warnungen. |
| Login und Menürechte | Gültige Konten funktionieren. Falsche Anmeldung und unzulässiges Schreiben werden abgewiesen. | Lokaler HTTP-Test bestätigte drei Logins, 401/403, öffentlichen Abruf, Eingabeprüfung und Erstellung. |
| Normaler Ablauf in Docker | Bestellung wird Ready und beide Ereignisse erscheinen. | PASS über Nginx, RabbitMQ und EventLogService. |
| Ausfall und Erholung | Bestellung bleibt beim Broker-Ausfall möglich. Ereignis erscheint nach Broker-Start. | PASS im Wiederholungslauf nach Korrektur der PowerShell-Auswertung. |
| Neustart | Menüs, Bestellungen und Events bleiben gespeichert. | PASS nach Neustart der drei Services. |
| Doppelte Zustellung | Dieselbe Event-ID erscheint einmal. | PASS nach Umstellung des Testversands auf curl. |
| Weiterführende Fälle | Isolation zweier Benutzer, parallele Statuswechsel, ungültige Nachrichten und ältere Tokens separat prüfen. | Für diese Fälle ist hier kein ausgeführter Nachweis dokumentiert. |

Die erste Wiederanlaufprüfung erreichte bei der Eventsuche das Zeitlimit. Im Testskript wurde die Auswertung der HTTP-Liste so korrigiert, dass PowerShell die einzelnen Ereignisse filtert. Der erste Duplikattest stoppte bereits beim HTTP-Client. Der zweite Lauf bestätigte mit curl beide Veröffentlichungen und den einmaligen Eintrag im Eventlog. Das vollständige [Testprotokoll](test-results/docker-end-to-end.md) hält die beobachteten Ergebnisse fest.

Für die Fehlersuche helfen die Statuscodes, Container-Logs und die Correlation-ID. Bei einer fehlenden Bestellung wird zuerst der HTTP-Aufruf geprüft. Bei einer gespeicherten Bestellung ohne Ereignis helfen die Outbox- und Consumer-Logs. Ein Health-Check bestätigt die Erreichbarkeit der Anwendung und bei den Datenservices den Zugriff auf die lokale Datenbank. Der erfolgreiche Nachrichtenfluss wird separat geprüft.

## 7. Start und Demonstration

1. Docker Desktop öffnen und im Repository-Verzeichnis arbeiten.
2. .env.example nach .env kopieren. Einen zufälligen JWT-Schlüssel mit mindestens 32 ASCII-Zeichen und lokale Passwörter für Admin, User1, User2 und RabbitMQ konfigurieren.
3. Mit `docker compose up --build -d` starten und mit `docker compose ps` den Zustand prüfen.
4. Den normalen Bestellablauf mit `powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\Verify-LunchOrder.ps1` ausführen.
5. Für die weiteren Prüfungen `Verify-Recovery.ps1` und `Verify-DuplicateEvent.ps1` im Ordner tests ausführen. Der Recovery-Test stoppt RabbitMQ kurz und startet danach drei Services neu.
6. Mit `docker compose down` beenden. Bei diesem Befehl bleiben die benannten Volumes erhalten.

Login-Daten und Schlüssel gehören in die lokale .env. Der Broker-Test nutzt eine lokale Demo. Für Produktion wären unter anderem TLS, eine geeignete Identitätslösung, Backups und eine Überwachung erforderlich, die auch den Nachrichtenfluss erfasst.

## 8. Zusammenarbeit und Reflexion

Amars Arbeitsbereich umfasste AuthService, MenuService, Infrastruktur und Integration. Navids Arbeitsbereich umfasste OrderService und EventLogService. Die Grundlagen kamen über getrennte Git-Branches zusammen. Fehlende Teile der Eventlog-Speicherung und des Nachrichtenempfangs wurden im Integrationsbranch ergänzt. Amar führte die dokumentierten Docker-Prüfungen in Visual Studio aus.

**Vor Abgabe durch Amar und Navid ergänzen:** Je einen kurzen persönlichen Abschnitt zu den eigenen Beiträgen, einer konkreten Schwierigkeit und dem Wichtigsten, das ihr daraus gelernt habt.

## 9. Grundlagen im Modul

Das mitgelieferte Bewertungsraster gewichtet Architektur (A1) und Migration (A2) mit je 10 %, Komponenten (B1) mit 25 %, Schnittstellen (C1) mit 20 %, Implementierung (D1) mit 25 % und Tests/Fehlersuche (D2) mit 10 %. Die Fachgrundlagen stammen aus den Modulaufträgen zu AuthService, EventLogService, Logging und Monitoring. Die technischen Vereinbarungen des Teams stehen im [Integrationsvertrag](../contracts/integration.md).
