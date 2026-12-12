# Docker-Gesamttest LunchOrder

Am 12. Dezember 2026 führte Amar den Test in der Developer-PowerShell von Visual Studio aus. Getesteter Integrationsstand: 0bf4709.

Docker Compose startete sechs Container. Die vier .NET-Services und RabbitMQ meldeten healthy. Für Nginx zeigte Compose den Status Up.

Das Skript tests/Verify-LunchOrder.ps1 meldete PASS für Bestellung 3c97bf29-6c35-4262-8aeb-07c7648f3f86. Der Test meldete sich als User und Admin an, las das Menü über Nginx, erstellte eine Bestellung und setzte ihren Status auf Ready. OrderCreated und OrderReady waren anschliessend im Eventlog abrufbar.

Dieser Test deckt den normalen Bestellablauf ab. Broker-Ausfall, doppelte Zustellung und Container-Neustart waren nicht Teil dieses Laufs.
