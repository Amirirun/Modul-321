# LunchOrder – Integration

- JSON camelCase, GUIDs, UTC, Preise als ganze Rappen.
- POST /api/auth/login nimmt username und password entgegen. Antwort: accessToken, expiresAt, username, role.
- JWT HS256, 60 Minuten, Issuer LunchOrder.Auth, Audience LunchOrder.Api. Claims sub als GUID, name und role (User oder Admin). MapInboundClaims=false, ClockSkew=30 Sekunden.
- GET /api/menus und GET /api/menus/{id} sind öffentlich. Menü: id, name, priceCents. POST /api/menus nimmt name und priceCents an und verlangt Admin.
- OrderService nutzt MenuService__BaseUrl=http://menuservice:8080. Die öffentliche Bestell-API liegt unter /api/orders; Eventlog intern unter /api/events.
- RabbitMQ: Host rabbitmq, Port 5672. Clients erhalten RabbitMq__Username und RabbitMq__Password aus LUNCH_RABBIT_USER und LUNCH_RABBIT_PASSWORD.
- Topic-Exchange lunchorder.events, dauerhafte Queue lunchorder.eventlog, Binding order.*. Routing Keys order.created und order.ready. Payload: eventId, eventType, schemaVersion, occurredAt, correlationId, data mit orderId, userId, menuId, menuName, priceCents, status.
- Gemäss Arbeitsauftrag: Dead-Letter-Exchange lunchorder.dead (direct), Queue lunchorder.eventlog.dead, Routing Key invalid.
- Navids Container heissen orderservice und eventlogservice und lauschen auf 8080. Je ein eigenes /data-Volume; Health-Check über /health.
- Nginx setzt X-Correlation-ID, OrderService gibt sie an MenuService und Ereignisse weiter.
