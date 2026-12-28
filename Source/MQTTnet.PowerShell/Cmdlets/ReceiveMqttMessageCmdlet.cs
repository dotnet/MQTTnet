// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Management.Automation;

namespace MQTTnet.PowerShell.Cmdlets;

[Cmdlet(VerbsCommunications.Receive, "MqttMessage")]
[OutputType(typeof(PsMqttMessage))]
public sealed class ReceiveMqttMessageCmdlet : PSCmdlet, IDisposable
{
    readonly CancellationTokenSource _stopping = new();

    [Parameter(Mandatory = true, ValueFromPipeline = true)]
    public required PsMqttSession Session { get; set; }

    [Parameter]
    [ValidateRange(0, int.MaxValue)]
    public int TimeoutSeconds { get; set; } = 0;

    public void Dispose()
    {
        _stopping.Dispose();
    }

    protected override void ProcessRecord()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        if (TimeoutSeconds > 0)
        {
            cancellation.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        }

        WriteVerbose("Waiting for next MQTT message...");

        try
        {
            WriteObject(Session.ReceiveAsync(cancellation.Token).AsTask().GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
            // Without a timeout, the user pressed Ctrl+C.
            if (!_stopping.IsCancellationRequested)
            {
                WriteWarning($"Timeout after {TimeoutSeconds} seconds, no message received.");
            }
        }
    }

    protected override void StopProcessing()
    {
        _stopping.Cancel();
    }
}
