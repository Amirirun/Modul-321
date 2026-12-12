$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$config = Get-Content .env -Raw | ConvertFrom-StringData
$base = 'http://127.0.0.1:8080'
function Compose {
    docker compose @args
    if ($LASTEXITCODE -ne 0) { throw "Docker Compose fehlgeschlagen: $args" }
}
function Wait-For($description, [scriptblock]$check) {
    for ($i=0; $i -lt 60; $i++) {
        try { if (& $check) { return } } catch {}
        Start-Sleep -Seconds 1
    }
    docker compose logs --tail 25 orderservice eventlogservice
    throw "Zeitlimit: $description"
}
function Login($name, $password) {
    (Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType application/json -TimeoutSec 5 -Body (@{username=$name;password=$password} | ConvertTo-Json)).accessToken
}
function Events {
    @((Invoke-RestMethod 'http://127.0.0.1:8083/api/events' -TimeoutSec 5) | Where-Object { $_.data.orderId -eq $order.id })
}
$token = Login user1 $config.LUNCH_USER1_PASSWORD
$menu = (Invoke-RestMethod "$base/api/menus" -TimeoutSec 5)[0]
if (!$menu.id) { throw 'Kein Testmenü vorhanden.' }
$headers = @{Authorization="Bearer $token"}
try {
    Compose stop rabbitmq
    $order = Invoke-RestMethod "$base/api/orders" -Method Post -Headers $headers -ContentType application/json -TimeoutSec 10 -Body (@{menuId=$menu.id} | ConvertTo-Json)
    if (!$order.id -or @(Events).Count -ne 0) { throw 'Bestellung oder Ereigniszustand während des Ausfalls unerwartet.' }
} finally {
    Compose start rabbitmq
}
Wait-For 'Nachlieferung von OrderCreated' { @(Events | Where-Object eventType -eq OrderCreated).Count -eq 1 }
Write-Output 'PASS: Bestellung beim Broker-Ausfall gespeichert und Ereignis nachgeliefert.'
Compose restart menuservice orderservice eventlogservice
Wait-For 'Daten nach Container-Neustart' {
    $orders = @(Invoke-RestMethod "$base/api/orders/my" -Headers $headers -TimeoutSec 5)
    $savedMenu = Invoke-RestMethod "$base/api/menus/$($menu.id)" -TimeoutSec 5
    ($order.id -in $orders.id) -and ($savedMenu.id -eq $menu.id) -and (@(Events | Where-Object eventType -eq OrderCreated).Count -eq 1)
}
Write-Output 'PASS: Menü, Bestellung und Ereignis nach Container-Neustart verfügbar.'
