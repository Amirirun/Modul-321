$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$config = Get-Content .env -Raw | ConvertFrom-StringData
$user = $config.LUNCH_RABBIT_USER
if (!$user) { $user = 'lunchorder' }
$auth = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("${user}:$($config.LUNCH_RABBIT_PASSWORD)"))
$eventId = [guid]::NewGuid().ToString()
$marker = [guid]::NewGuid().ToString()
$payload = [ordered]@{
    eventId=$eventId; eventType='OrderCreated'; schemaVersion=1
    occurredAt=[DateTime]::UtcNow.ToString('o'); correlationId='duplicate-test'
    data=@{orderId=[guid]::NewGuid().ToString(); userId=[guid]::NewGuid().ToString(); menuId=[guid]::NewGuid().ToString(); menuName='Duplicate test'; priceCents=100; status='Created'}
}
function Publish {
    $body = @{properties=@{delivery_mode=2}; routing_key='order.created'; payload=($payload | ConvertTo-Json -Compress -Depth 8); payload_encoding='string'} | ConvertTo-Json -Compress
    $response = $body | docker compose exec -T authservice curl -fsS --max-time 10 --user "${user}:$($config.LUNCH_RABBIT_PASSWORD)" --header 'Content-Type:application/json' --data-binary '@-' 'http://rabbitmq:15672/api/exchanges/%2F/lunchorder.events/publish'
    if ($LASTEXITCODE -ne 0 -or !(($response | ConvertFrom-Json).routed)) { throw 'RabbitMQ did not route the test event.' }
}
Publish
Publish
$payload.eventId = $marker
Publish
for ($i=0; $i -lt 30; $i++) {
    $events = Invoke-RestMethod 'http://127.0.0.1:8083/api/events' -TimeoutSec 5
    if ($marker -in $events.eventId) {
        if (@($events | Where-Object eventId -eq $eventId).Count -ne 1) { throw 'Expected exactly one saved event for the duplicate ID.' }
        Write-Output 'PASS: RabbitMQ routed the duplicate twice, and the event log contains it once.'
        return
    }
    Start-Sleep -Seconds 1
}
throw 'Timed out waiting for the final test event.'
