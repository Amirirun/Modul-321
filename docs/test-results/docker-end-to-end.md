# Docker-Gesamttest LunchOrder

Am 12. Dezember 2026 führte Amar den Test in der Developer-PowerShell von Visual Studio aus. Getesteter Integrationsstand: 0bf4709.

Docker Compose startete sechs Container. Die vier .NET-Services und RabbitMQ meldeten healthy. Für Nginx zeigte Compose den Status Up.

Das Skript tests/Verify-LunchOrder.ps1 meldete PASS für Bestellung 3c97bf29-6c35-4262-8aeb-07c7648f3f86. Der Test meldete sich als User und Admin an, las das Menü über Nginx, erstellte eine Bestellung und setzte ihren Status auf Ready. OrderCreated und OrderReady waren anschliessend im Eventlog abrufbar.

Dieser Test deckt den normalen Bestellablauf ab. Broker-Ausfall, doppelte Zustellung und Container-Neustart waren nicht Teil dieses Laufs.

## Wiederanlauf und Datenhaltbarkeit

Der erste Skriptlauf erreichte das Zeitlimit bei der Suche nach dem Ereignis. Nach Korrektur der PowerShell-Auswertung zeigte der zweite Lauf beide PASS-Meldungen. Die Bestellung wurde trotz gestopptem RabbitMQ gespeichert. Nach dem Broker-Start erschien OrderCreated im Eventlog. Nach dem Neustart von MenuService, OrderService und EventLogService waren Menü, Bestellung und Ereignis weiterhin abrufbar.

## Doppelte Zustellung

Der erste Versuch scheiterte beim HTTP-Aufruf mit wget. Nach der Umstellung auf curl bestätigte der zweite Lauf, dass RabbitMQ beide Veröffentlichungen derselben Event-ID akzeptierte. Nachdem ein anschliessendes Kontrollereignis im Eventlog erschien, lieferte die Abfrage genau einen Eintrag für die doppelte Event-ID.
