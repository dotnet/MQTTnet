param(
    [string] $Broker = "localhost",
    [int] $Port = 1883
)

Import-Module ./bin/Debug/net8.0/MQTTnet.PowerShell.dll

$session = New-MqttSession
Connect-MqttSession -Session $session -Host $Broker -Port $Port

# MQTT uses "#" (all levels) and "+" (one level) as wildcards, not "*".
Subscribe-MqttTopic -Session $session -Topic "test/#"
Publish-MqttMessage -Session $session -Topic "test/demo" -Payload "Hello from PowerShell"

# Option 1: Read the messages in a loop. Use this if there are many messages.
# The loop ends if there is no message for 5 seconds.
while ($message = Receive-MqttMessage -Session $session -TimeoutSeconds 5) {
    Write-Host "Received: $($message.Topic) = $($message.Payload)"
}

# Option 2: Run an action for every message. PowerShell only runs it when the script is not busy.
$handler = Register-MqttMessageHandler -Session $session -Action {
    Write-Host "Handler: $($EventArgs.Topic) = $($EventArgs.Payload)"
}

Publish-MqttMessage -Session $session -Topic "test/demo" -Payload "Hello again"
1..10 | ForEach-Object { Start-Sleep -Milliseconds 100 }
Unregister-Event -SourceIdentifier $handler.Name

Disconnect-MqttSession -Session $session
Remove-MqttSession -Session $session
