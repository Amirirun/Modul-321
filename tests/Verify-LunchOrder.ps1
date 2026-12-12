$ErrorActionPreference = 'Stop'
$config = Get-Content (Join-Path $PSScriptRoot '../.env') -Raw | ConvertFrom-StringData
$gateway = 'http://127.0.0.1:8080'
function Login($name, $password) {
    $body = @{username=$name; password=$password} | ConvertTo-Json
    (Invoke-RestMethod "$gateway/api/auth/login" -Method Post -ContentType application/json -Body $body -TimeoutSec 10).accessToken
}
$user = Login user1 $config.LUNCH_USER1_PASSWORD
$admin = Login admin $config.LUNCH_ADMIN_PASSWORD
$menu = (Invoke-RestMethod "$gateway/api/menus" -TimeoutSec 10)[0]
if (!$menu.id) { throw 'Kein Testmenü vorhanden.' }
$order = Invoke-RestMethod "$gateway/api/orders" -Method Post -ContentType application/json -Headers @{Authorization="Bearer $user"} -Body (@{menuId=$menu.id} | ConvertTo-Json) -TimeoutSec 10
$ready = Invoke-RestMethod "$gateway/api/orders/$($order.id)/ready" -Method Patch -Headers @{Authorization="Bearer $admin"} -TimeoutSec 10
if ($ready.status -ne 'Ready') { throw 'Bestellung wurde nicht als Ready gespeichert.' }
for ($i = 0; $i -lt 20; $i++) {
    $events = @(Invoke-RestMethod 'http://127.0.0.1:8083/api/events' -TimeoutSec 10 | Where-Object { $_.data.orderId -eq $order.id })
    if ('OrderCreated' -in $events.eventType -and 'OrderReady' -in $events.eventType) {
        Write-Output "PASS: Bestellung $($order.id) ist Ready. OrderCreated und OrderReady sind im Eventlog."
        return
    }
    Start-Sleep -Seconds 1
}
throw 'Mindestens ein Bestellereignis fehlt im Eventlog.'
