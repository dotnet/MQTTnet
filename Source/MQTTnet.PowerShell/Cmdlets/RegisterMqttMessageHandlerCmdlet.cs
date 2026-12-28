using System.Management.Automation;

namespace MQTTnet.PowerShell.Cmdlets;

[Cmdlet(VerbsLifecycle.Register, "MqttMessageHandler")]
[OutputType(typeof(PSEventJob))]
public class RegisterMqttMessageHandlerCmdlet : PSCmdlet
{
    [Parameter(Mandatory = true)]
    public required ScriptBlock Action { get; set; }

    [Parameter(Mandatory = true, ValueFromPipeline = true)]
    public required PsMqttSession Session { get; set; }

    protected override void ProcessRecord()
    {
        // The messages arrive on a thread without a runspace. The event manager of PowerShell queues
        // them and runs the action in the runspace of the user (same as Register-ObjectEvent).
        var subscriber = Events.SubscribeEvent(
            Session,
            nameof(PsMqttSession.MessageReceived),
            Guid.NewGuid().ToString(),
            null,
            Action,
            false,
            false);

        // The name of the job is the source identifier for Unregister-Event.
        WriteObject(subscriber.Action);
    }
}
