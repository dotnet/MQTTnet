// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MQTTnet.Adapter;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Server;
using MQTTnet.Tests.Mockups;

namespace MQTTnet.Tests.Clients.MqttClient;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class MqttClient_Tests : BaseTestClass
{
    [TestMethod]
    [DataRow(MqttQualityOfServiceLevel.ExactlyOnce)]
    [DataRow(MqttQualityOfServiceLevel.AtMostOnce)]
    [DataRow(MqttQualityOfServiceLevel.AtLeastOnce)]
    public async Task Concurrent_Processing(MqttQualityOfServiceLevel qos)
    {
        long concurrency = 0;
        var success = false;

        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var publisher = await testEnvironment.ConnectClient();
        var subscriber = await testEnvironment.ConnectClient(new MqttClientOptionsBuilder().WithClientId(qos.ToString()));
        await subscriber.SubscribeAsync("#", qos);

        subscriber.ApplicationMessageReceivedAsync += e =>
        {
            e.AutoAcknowledge = false;

            async Task InvokeInternal()
            {
                if (Interlocked.Increment(ref concurrency) > 1)
                {
                    success = true;
                }

                await Task.Delay(100);
                Interlocked.Decrement(ref concurrency);
            }

            _ = InvokeInternal();
            return CompletedTask.Instance;
        };

        var publishes = Task.WhenAll(publisher.PublishStringAsync("a", null, qos), publisher.PublishStringAsync("b", null, qos));

        await Task.Delay(200);

        await publishes;
        Assert.IsTrue(success);
    }

    [TestMethod]
    public async Task Connect_Disconnect_Connect()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var clientOptions = testEnvironment.CreateDefaultClientOptions();
        var client = testEnvironment.CreateClient();

        await client.ConnectAsync(clientOptions);
        await client.DisconnectAsync();
        await client.ConnectAsync(clientOptions);
    }

    [TestMethod]
    public Task Connect_Multiple_Times_Should_Fail()
    {
        return Assert.ThrowsExactlyAsync<InvalidOperationException>(async () =>
        {
            using var testEnvironment = CreateTestEnvironment();
            await testEnvironment.StartServer();

            var clientOptions = testEnvironment.CreateDefaultClientOptions();
            var client = testEnvironment.CreateClient();

            await client.ConnectAsync(clientOptions);
            await client.ConnectAsync(clientOptions);
        });
    }

    [TestMethod]
    public async Task Deferred_Acknowledge_After_Disconnect_Throws_Not_Connected()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var publisher = await testEnvironment.ConnectClient();
        var subscriber = await testEnvironment.ConnectClient();
        await subscriber.SubscribeAsync("A", MqttQualityOfServiceLevel.AtLeastOnce);

        var received = new TaskCompletionSource<MqttApplicationMessageReceivedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        subscriber.ApplicationMessageReceivedAsync += e =>
        {
            e.AutoAcknowledge = false;
            received.TrySetResult(e);
            return CompletedTask.Instance;
        };

        await publisher.PublishStringAsync("A", "x", MqttQualityOfServiceLevel.AtLeastOnce);
        var eventArgs = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await subscriber.DisconnectAsync();

        await Assert.ThrowsExactlyAsync<MqttClientNotConnectedException>(() => eventArgs.AcknowledgeAsync(CancellationToken.None));
    }

    [TestMethod]
    public async Task Disconnect_Event_Contains_Exception()
    {
        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        Exception ex = null;
        client.DisconnectedAsync += e =>
        {
            ex = e.Exception;
            return CompletedTask.Instance;
        };

        try
        {
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("wrong-server").Build());
        }
        catch
        {
            // Ignore errors.
        }

        await Task.Delay(500);

        Assert.IsNotNull(ex);
        Assert.IsInstanceOfType<MqttCommunicationException>(ex);
        Assert.IsInstanceOfType<SocketException>(ex.InnerException);
    }

    [TestMethod]
    public async Task Ensure_Queue_Drain()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        var server = await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectLowLevelClient();

        var i = 0;
        server.InterceptingPublishAsync += _ =>
        {
            i++;
            return CompletedTask.Instance;
        };

        await client.SendAsync(
            new MqttConnectPacket
            {
                ClientId = "Ensure_Queue_Drain_Test"
            },
            CancellationToken.None);

        await client.SendAsync(
            new MqttPublishPacket
            {
                Topic = "Test"
            },
            CancellationToken.None);

        await Task.Delay(500);

        // This will simulate a device which closes the connection directly
        // after sending the data so do delay is added between send and dispose!
        client.Dispose();

        await Task.Delay(1000);

        Assert.AreEqual(1, i);
    }

    [TestMethod]
    public async Task Fire_Disconnected_Event_On_Server_Shutdown()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        var server = await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        var handlerFired = false;
        client.DisconnectedAsync += _ =>
        {
            handlerFired = true;
            return CompletedTask.Instance;
        };

        await server.StopAsync();

        await Task.Delay(4000);

        Assert.IsTrue(handlerFired);
    }

    [TestMethod]
    public async Task Frequent_Connects()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var clients = new List<IMqttClient>(100);
        for (var i = 0; i < 100; i++)
        {
            clients.Add(await testEnvironment.ConnectClient(new MqttClientOptionsBuilder().WithClientId("a")));
        }

        await Task.Delay(500);

        var clientStatus = await testEnvironment.Server.GetClientsAsync();
        var sessionStatus = await testEnvironment.Server.GetSessionsAsync();

        for (var i = 0; i < 98; i++)
        {
            Assert.IsFalse(clients[i].TryPingAsync().GetAwaiter().GetResult(), $"clients[{i}] is not connected");
        }

        Assert.IsTrue(clients[99].TryPingAsync().GetAwaiter().GetResult());

        Assert.HasCount(1, clientStatus);
        Assert.HasCount(1, sessionStatus);

        var receiveClient = clients[99];
        object receivedPayload = null;
        receiveClient.ApplicationMessageReceivedAsync += e =>
        {
            receivedPayload = e.ApplicationMessage.ConvertPayloadToString();
            return CompletedTask.Instance;
        };

        await receiveClient.SubscribeAsync("x");

        var sendClient = await testEnvironment.ConnectClient();
        await sendClient.PublishStringAsync("x", "1");

        await Task.Delay(250);

        Assert.AreEqual("1", receivedPayload);
    }

    [TestMethod]
    public async Task Invalid_Connect_Throws_Exception()
    {
        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        try
        {
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("wrong-server").Build());

            Assert.Fail("Must fail!");
        }
        catch (Exception exception)
        {
            Assert.IsNotNull(exception);
            Assert.IsInstanceOfType<MqttCommunicationException>(exception);
            Assert.IsInstanceOfType<SocketException>(exception.InnerException);
        }
    }

    [TestMethod]
    public async Task No_Payload()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var sender = await testEnvironment.ConnectClient();
        var receiver = await testEnvironment.ConnectClient();

        var message = new MqttApplicationMessageBuilder().WithTopic("A");

        await receiver.SubscribeAsync(
            new MqttClientSubscribeOptions
            {
                TopicFilters =
                [
                    new() { Topic = "#" }
                ]
            },
            CancellationToken.None);

        MqttApplicationMessage receivedMessage = null;
        receiver.ApplicationMessageReceivedAsync += e =>
        {
            receivedMessage = e.ApplicationMessage;
            return CompletedTask.Instance;
        };

        await sender.PublishAsync(message.Build(), CancellationToken.None);

        await Task.Delay(1000);

        Assert.IsNotNull(receivedMessage);
        Assert.AreEqual("A", receivedMessage.Topic);
        Assert.AreEqual(0, receivedMessage.Payload.Length);
    }

    [TestMethod]
    public async Task NoConnectedHandler_Connect_DoesNotThrowException()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();

        Assert.IsTrue(client.TryPingAsync().GetAwaiter().GetResult());
    }

    [TestMethod]
    public async Task NoDisconnectedHandler_Disconnect_DoesNotThrowException()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();
        Assert.IsTrue(client.TryPingAsync().GetAwaiter().GetResult());

        await client.DisconnectAsync();

        Assert.IsFalse(client.TryPingAsync().GetAwaiter().GetResult());
    }

    [TestMethod]
    public async Task PacketIdentifier_In_Publish_Result()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        var result = await client.PublishStringAsync("a", "a");
        Assert.IsNull(result.PacketIdentifier);

        result = await client.PublishStringAsync("b", "b");
        Assert.IsNull(result.PacketIdentifier);

        result = await client.PublishStringAsync("a", "a", MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.AreEqual((ushort)1, result.PacketIdentifier);

        result = await client.PublishStringAsync("b", "b", MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.AreEqual((ushort)2, result.PacketIdentifier);

        result = await client.PublishStringAsync("a", "a", MqttQualityOfServiceLevel.ExactlyOnce);
        Assert.AreEqual((ushort)3, result.PacketIdentifier);

        result = await client.PublishStringAsync("b", "b", MqttQualityOfServiceLevel.ExactlyOnce);
        Assert.AreEqual((ushort)4, result.PacketIdentifier);
    }

    [TestMethod]
    public async Task Preserve_Message_Order()
    {
        // The messages are sent in reverse or to ensure that the delay in the handler
        // needs longer for the first messages and later messages may be processed earlier (if there
        // is an issue).
        const int MessagesCount = 50;

        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var client1 = await testEnvironment.ConnectClient();
        await client1.SubscribeAsync("x");

        var receivedValues = new List<int>(MessagesCount);

        async Task Handler1(MqttApplicationMessageReceivedEventArgs eventArgs)
        {
            var value = int.Parse(eventArgs.ApplicationMessage.ConvertPayloadToString(), CultureInfo.InvariantCulture);
            await Task.Delay(value);

            lock (receivedValues)
            {
                receivedValues.Add(value);
            }
        }

        client1.ApplicationMessageReceivedAsync += Handler1;

        var client2 = await testEnvironment.ConnectClient();
        for (var i = MessagesCount; i > 0; i--)
        {
            await client2.PublishStringAsync("x", i.ToString(CultureInfo.InvariantCulture));
        }

        await Task.Delay(5000);

        for (var i = MessagesCount; i > 0; i--)
        {
            Assert.AreEqual(i, receivedValues[MessagesCount - i]);
        }
    }

    [TestMethod]
    public async Task Preserve_Message_Order_With_Delayed_Acknowledgement()
    {
        // The messages are sent in reverse or to ensure that the delay in the handler
        // needs longer for the first messages and later messages may be processed earlier (if there
        // is an issue).
        const int MessagesCount = 50;

        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var client1 = await testEnvironment.ConnectClient();
        await client1.SubscribeAsync("x", MqttQualityOfServiceLevel.ExactlyOnce);

        var receivedValues = new List<int>(MessagesCount);

        client1.ApplicationMessageReceivedAsync += Handler1;

        var client2 = await testEnvironment.ConnectClient();
        for (var i = MessagesCount; i > 0; i--)
        {
            await client2.PublishStringAsync("x", i.ToString(CultureInfo.InvariantCulture), MqttQualityOfServiceLevel.ExactlyOnce);
        }

        await Task.Delay(5000);

        for (var i = MessagesCount; i > 0; i--)
        {
            Assert.AreEqual(i, receivedValues[MessagesCount - i]);
        }

        return;

        Task Handler1(MqttApplicationMessageReceivedEventArgs eventArgs)
        {
            var value = int.Parse(eventArgs.ApplicationMessage.ConvertPayloadToString(), CultureInfo.InvariantCulture);
            eventArgs.AutoAcknowledge = false;
            Task.Delay(value).ContinueWith(_ => eventArgs.AcknowledgeAsync(CancellationToken.None));

            Debug.WriteLine($"received {value}");
            lock (receivedValues)
            {
                receivedValues.Add(value);
            }

            return CompletedTask.Instance;
        }
    }

    [TestMethod]
    public async Task Publish_QoS_0_Over_Period_Exceeding_KeepAlive()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        const int KeepAlivePeriodSecs = 3;

        await testEnvironment.StartServer();

        var options = new MqttClientOptionsBuilder().WithKeepAlivePeriod(TimeSpan.FromSeconds(KeepAlivePeriodSecs));
        var client = await testEnvironment.ConnectClient(options);
        var message = new MqttApplicationMessageBuilder().WithTopic("a").Build();

        try
        {
            // Publish messages over a time period exceeding the keep alive period.
            // This should not cause an exception because of, i.e. "Client disconnected".

            for (var count = 0; count < KeepAlivePeriodSecs * 3; ++count)
            {
                // Send Publish requests well before the keep alive period expires
                await client.PublishAsync(message);
                await Task.Delay(1000);
            }
        }
        catch (Exception ex)
        {
            Assert.Fail(ex.Message);
        }
    }

    [TestMethod]
    public async Task KeepAlive_Ping_Send_Timeout_Raises_Disconnected()
    {
        var adapterFactory = new KeepAliveTimeoutAdapterFactory();
        var disconnected = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var client = new MqttClientFactory().CreateMqttClient(adapterFactory);
        client.DisconnectedAsync += eventArgs =>
        {
            disconnected.TrySetResult(eventArgs);
            return CompletedTask.Instance;
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer("localhost")
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(1))
            .Build();

        await client.ConnectAsync(options);

        await adapterFactory.Adapter.PingRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var disconnectedEventArgs = await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.IsTrue(disconnectedEventArgs.ClientWasConnected);
        Assert.IsInstanceOfType<OperationCanceledException>(disconnectedEventArgs.Exception);
        Assert.IsFalse(client.IsConnected);
    }

    [TestMethod]
    public async Task KeepAlive_Timeout_Raises_Disconnected_While_Publishing()
    {
        var adapterFactory = new KeepAliveTimeoutAdapterFactory();
        var disconnected = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var client = new MqttClientFactory().CreateMqttClient(adapterFactory);
        client.DisconnectedAsync += eventArgs =>
        {
            disconnected.TrySetResult(eventArgs);
            return CompletedTask.Instance;
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer("localhost")
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(1))
            .Build();

        await client.ConnectAsync(options);

        var message = new MqttApplicationMessageBuilder().WithTopic("keep-alive").Build();
        using var publishCancellation = new CancellationTokenSource();
        var publishTask = Task.Run(async () =>
        {
            try
            {
                while (!disconnected.Task.IsCompleted)
                {
                    await client.PublishAsync(message, publishCancellation.Token);
                    await Task.Delay(TimeSpan.FromMilliseconds(100), publishCancellation.Token);
                }
            }
            catch (OperationCanceledException) when (publishCancellation.IsCancellationRequested)
            {
            }
            catch (MqttClientNotConnectedException) when (disconnected.Task.IsCompleted)
            {
            }
        });

        try
        {
            var disconnectedEventArgs = await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.IsTrue(disconnectedEventArgs.ClientWasConnected);
            Assert.IsInstanceOfType<OperationCanceledException>(disconnectedEventArgs.Exception);
            Assert.IsFalse(client.IsConnected);
        }
        finally
        {
            await publishCancellation.CancelAsync();
            await publishTask;
        }
    }

    [TestMethod]
    public async Task Publish_QoS_1_In_ApplicationMessageReceiveHandler()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        const string client1Topic = "client1/topic";
        const string client2Topic = "client2/topic";
        const string expectedClient2Message = "hello client2";

        var client1 = await testEnvironment.ConnectClient();
        client1.ApplicationMessageReceivedAsync += async _ =>
        {
            await client1.PublishStringAsync(client2Topic, expectedClient2Message, MqttQualityOfServiceLevel.AtLeastOnce);
        };

        await client1.SubscribeAsync(client1Topic, MqttQualityOfServiceLevel.AtLeastOnce);

        var client2 = await testEnvironment.ConnectClient();

        var client2TopicResults = new List<string>();

        client2.ApplicationMessageReceivedAsync += e =>
        {
            client2TopicResults.Add(Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray()));
            return CompletedTask.Instance;
        };

        await client2.SubscribeAsync(client2Topic);

        var client3 = await testEnvironment.ConnectClient();
        var message = new MqttApplicationMessageBuilder().WithTopic(client1Topic).Build();
        await client3.PublishAsync(message);
        await client3.PublishAsync(message);

        await Task.Delay(500);

        Assert.HasCount(2, client2TopicResults);
        Assert.AreEqual(expectedClient2Message, client2TopicResults[0]);
        Assert.AreEqual(expectedClient2Message, client2TopicResults[1]);
    }

    [TestMethod]
    public async Task Publish_With_Correct_Retain_Flag()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var receivedMessages = new List<MqttApplicationMessage>();

        var client1 = await testEnvironment.ConnectClient();
        client1.ApplicationMessageReceivedAsync += e =>
        {
            lock (receivedMessages)
            {
                receivedMessages.Add(e.ApplicationMessage);
            }

            return CompletedTask.Instance;
        };

        await client1.SubscribeAsync("a");

        var client2 = await testEnvironment.ConnectClient();
        var message = new MqttApplicationMessageBuilder().WithTopic("a").WithRetainFlag().Build();
        await client2.PublishAsync(message);

        await Task.Delay(500);

        Assert.HasCount(1, receivedMessages);
        Assert.IsFalse(receivedMessages[0].Retain); // Must be false even if set above!
    }

    [TestMethod]
    public async Task Reconnect()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        var server = await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        await Task.Delay(500);
        Assert.IsTrue(await client.TryPingAsync());

        await server.StopAsync();
        await Task.Delay(500);
        Assert.IsFalse(await client.TryPingAsync());

        await server.StartAsync();
        await Task.Delay(500);

        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", testEnvironment.ServerPort).Build());
        Assert.IsTrue(await client.TryPingAsync());
    }

    [TestMethod]
    public async Task Reconnect_From_Disconnected_Event()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        testEnvironment.IgnoreClientLogErrors = true;

        var client = testEnvironment.CreateClient();

        var tries = 0;
        var maxTries = 3;

        client.DisconnectedAsync += async _ =>
        {
            if (tries >= maxTries)
            {
                return;
            }

            Interlocked.Increment(ref tries);

            await Task.Delay(100);
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", testEnvironment.ServerPort).Build());
        };

        try
        {
            await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", testEnvironment.ServerPort).Build());
            Assert.Fail("Must fail!");
        }
        catch
        {
            // Ignore errors.
        }

        SpinWait.SpinUntil(() => tries >= maxTries, 10000);

        Assert.AreEqual(maxTries, tries);
    }

    [TestMethod]
    public async Task Reconnect_While_Server_Offline()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        testEnvironment.IgnoreClientLogErrors = true;

        var server = await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        await Task.Delay(500);
        Assert.IsTrue(client.TryPingAsync().GetAwaiter().GetResult());

        await server.StopAsync();
        await Task.Delay(500);
        Assert.IsFalse(client.TryPingAsync().GetAwaiter().GetResult());

        for (var i = 0; i < 5; i++)
        {
            try
            {
                await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", testEnvironment.ServerPort).Build());
                Assert.Fail("Must fail!");
            }
            catch
            {
                // Ignore errors.
            }
        }

        await server.StartAsync();
        await Task.Delay(500);

        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", testEnvironment.ServerPort).Build());
        await client.PingAsync();
    }

    [TestMethod]
    public async Task Send_Manual_Ping()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        await client.PingAsync(CancellationToken.None);
    }

    [TestMethod]
    public async Task Send_Reply_For_Any_Received_Message()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var client1 = await testEnvironment.ConnectClient();
        await client1.SubscribeAsync("request/+");

        async Task Handler1(MqttApplicationMessageReceivedEventArgs eventArgs)
        {
            await client1.PublishStringAsync($"reply/{eventArgs.ApplicationMessage.Topic}");
        }

        client1.ApplicationMessageReceivedAsync += Handler1;

        var client2 = await testEnvironment.ConnectClient();
        await client2.SubscribeAsync("reply/#");

        var replies = new List<string>();

        Task Handler2(MqttApplicationMessageReceivedEventArgs eventArgs)
        {
            lock (replies)
            {
                replies.Add(eventArgs.ApplicationMessage.Topic);
            }

            return CompletedTask.Instance;
        }

        client2.ApplicationMessageReceivedAsync += Handler2;

        await Task.Delay(500);

        await client2.PublishStringAsync("request/a");
        await client2.PublishStringAsync("request/b");
        await client2.PublishStringAsync("request/c");

        await Task.Delay(500);

        Assert.AreEqual("reply/request/a,reply/request/b,reply/request/c", string.Join(",", replies));
    }

    [TestMethod]
    public async Task Send_Reply_In_Message_Handler()
    {
        using var testEnvironment = new TestEnvironment();
        await testEnvironment.StartServer();
        var client1 = await testEnvironment.ConnectClient();
        var client2 = await testEnvironment.ConnectClient();

        await client1.SubscribeAsync("#");
        await client2.SubscribeAsync("#");

        var replyReceived = false;

        client1.ApplicationMessageReceivedAsync += e =>
        {
            if (e.ApplicationMessage.Topic == "reply")
            {
                replyReceived = true;
            }

            return CompletedTask.Instance;
        };

        client2.ApplicationMessageReceivedAsync += async e =>
        {
            if (e.ApplicationMessage.Topic == "request")
            {
                // Use AtMostOnce here because with QoS 1 or even QoS 2 the process waits for
                // the ACK etc. The problem is that the SpinUntil below only waits until the
                // flag is set. It does not wait until the client has sent the ACK
                await client2.PublishStringAsync("reply");
            }
        };

        await client1.PublishStringAsync("request", null, MqttQualityOfServiceLevel.AtLeastOnce);

        await Task.Delay(500);

        SpinWait.SpinUntil(() => replyReceived, TimeSpan.FromSeconds(10));

        await Task.Delay(500);

        Assert.IsTrue(replyReceived);
    }

    [TestMethod]
    public async Task Send_Reply_In_Message_Handler_For_Same_Client()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        await client.SubscribeAsync("#");

        var replyReceived = false;

        client.ApplicationMessageReceivedAsync += e =>
        {
            if (e.ApplicationMessage.Topic == "request")
            {
#pragma warning disable 4014
                Task.Run(() => client.PublishStringAsync("reply", null, MqttQualityOfServiceLevel.AtLeastOnce));
#pragma warning restore 4014
            }
            else
            {
                replyReceived = true;
            }

            return CompletedTask.Instance;
        };

        await client.PublishStringAsync("request", null, MqttQualityOfServiceLevel.AtLeastOnce);

        SpinWait.SpinUntil(() => replyReceived, TimeSpan.FromSeconds(10));

        Assert.IsTrue(replyReceived);
    }

    [TestMethod]
    public async Task Set_ClientWasConnected_On_ClientDisconnect()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        Assert.IsTrue(client.TryPingAsync().GetAwaiter().GetResult());
        client.DisconnectedAsync += e =>
        {
            Assert.IsTrue(e.ClientWasConnected);
            return CompletedTask.Instance;
        };

        await client.DisconnectAsync();
        await Task.Delay(200);
    }

    [TestMethod]
    public async Task Set_ClientWasConnected_On_ServerDisconnect()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        var server = await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        Assert.IsTrue(client.TryPingAsync().GetAwaiter().GetResult());
        client.DisconnectedAsync += e =>
        {
            Assert.IsTrue(e.ClientWasConnected);
            return CompletedTask.Instance;
        };

        await server.StopAsync();
        await Task.Delay(4000);
    }


    [TestMethod]
    public async Task Subscribe_In_Callback_Events()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var receivedMessages = new List<MqttApplicationMessage>();

        var client = testEnvironment.CreateClient();

        client.ConnectedAsync += async e =>
        {
            await client.SubscribeAsync("RCU/P1/H0001/R0003");

            var msg = new MqttApplicationMessageBuilder().WithPayload("DA|18RS00SC00XI0000RV00R100R200R300R400L100L200L300L400Y100Y200AC0102031800BELK0000BM0000|")
                .WithTopic("RCU/P1/H0001/R0003");

            await client.PublishAsync(msg.Build());
        };

        client.ApplicationMessageReceivedAsync += e =>
        {
            lock (receivedMessages)
            {
                receivedMessages.Add(e.ApplicationMessage);
            }

            return CompletedTask.Instance;
        };

        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", testEnvironment.ServerPort).Build());

        await Task.Delay(500);

        Assert.HasCount(1, receivedMessages);
        Assert.AreEqual("DA|18RS00SC00XI0000RV00R100R200R300R400L100L200L300L400Y100Y200AC0102031800BELK0000BM0000|", receivedMessages.First().ConvertPayloadToString());
    }

    [TestMethod]
    public async Task Subscribe_With_QoS2()
    {
        using var testEnvironment = new TestEnvironment();
        await testEnvironment.StartServer();
        var client1 = await testEnvironment.ConnectClient(o => o.WithProtocolVersion(MqttProtocolVersion.V500));
        var client2 = await testEnvironment.ConnectClient(o => o.WithProtocolVersion(MqttProtocolVersion.V500));

        var disconnectedFired = false;
        client1.DisconnectedAsync += c =>
        {
            disconnectedFired = true;
            return CompletedTask.Instance;
        };

        var messageReceived = false;
        client1.ApplicationMessageReceivedAsync += _ =>
        {
            messageReceived = true;
            return CompletedTask.Instance;
        };

        await client1.SubscribeAsync(new MqttTopicFilterBuilder().WithTopic("topic1").WithExactlyOnceQoS().Build());

        await Task.Delay(500);

        var message = new MqttApplicationMessageBuilder().WithTopic("topic1")
            .WithPayload("Hello World")
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
            .WithRetainFlag()
            .Build();

        await client2.PublishAsync(message);
        await Task.Delay(500);

        Assert.IsTrue(messageReceived);
        Assert.IsTrue(client1.TryPingAsync().GetAwaiter().GetResult());
        Assert.IsFalse(disconnectedFired);
    }

    // Regression test for issue #2079.
    // A late PUBACK (one whose matching publish request was already cancelled or timed
    // out client-side) must NOT raise a protocol violation and must NOT disconnect the
    // client. Before the fix, the client received the late PUBACK, failed to find a
    // waiter and threw a MqttProtocolViolationException, tearing down the connection.
    [TestMethod]
    [DataRow(MqttQualityOfServiceLevel.AtLeastOnce)]
    [DataRow(MqttQualityOfServiceLevel.ExactlyOnce)]
    public async Task Cancelled_Publish_Does_Not_Disconnect_Client(MqttQualityOfServiceLevel qos)
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        var server = await testEnvironment.StartServer();

        // Delay the broker's acknowledgement long enough for the publish caller to give
        // up. When the caller's cancellation token fires the awaitable is removed; the
        // (slightly later) PUBACK / PUBREC then arrives without a matching waiter.
        server.InterceptingPublishAsync += async e =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
        };

        var client = await testEnvironment.ConnectClient();

        var disconnected = false;
        client.DisconnectedAsync += _ =>
        {
            disconnected = true;
            return CompletedTask.Instance;
        };

        var message = new MqttApplicationMessageBuilder().WithTopic("late-ack").WithQualityOfServiceLevel(qos).Build();

        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250)))
        {
            await Assert.ThrowsExactlyAsync<MqttCommunicationTimedOutException>(() => client.PublishAsync(message, cts.Token));
        }

        // Wait long enough for the delayed broker acknowledgement to come back.
        await Task.Delay(TimeSpan.FromSeconds(3));

        Assert.IsFalse(disconnected, "Client must not disconnect when a late acknowledgement arrives.");
        Assert.IsTrue(client.IsConnected, "Client must still be connected after a late acknowledgement.");

        // The connection must remain usable for further publishes.
        var followUp = new MqttApplicationMessageBuilder().WithTopic("late-ack").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce).Build();
        await client.PublishAsync(followUp);
    }

    // Regression test for issue #2078.
    // The MqttClient must support concurrent publishes from multiple threads without
    // dropping messages, mismatching acknowledgements or disconnecting the client.
    [TestMethod]
    [DataRow(MqttQualityOfServiceLevel.AtMostOnce)]
    [DataRow(MqttQualityOfServiceLevel.AtLeastOnce)]
    [DataRow(MqttQualityOfServiceLevel.ExactlyOnce)]
    public async Task Concurrent_Publish_From_Multiple_Threads(MqttQualityOfServiceLevel qos)
    {
        const int Threads = 8;
        const int MessagesPerThread = 250;

        using var testEnvironment = new TestEnvironment(TestContext);
        await testEnvironment.StartServer();

        var publisher = await testEnvironment.ConnectClient();

        var subscriber = await testEnvironment.ConnectClient();
        var receivedCount = 0;
        subscriber.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedCount);
            return CompletedTask.Instance;
        };
        await subscriber.SubscribeAsync("concurrent/#", qos);

        var disconnected = false;
        publisher.DisconnectedAsync += _ =>
        {
            disconnected = true;
            return CompletedTask.Instance;
        };

        var tasks = Enumerable.Range(0, Threads).Select(threadIndex => Task.Run(async () =>
        {
            for (var i = 0; i < MessagesPerThread; i++)
            {
                var message = new MqttApplicationMessageBuilder()
                    .WithTopic($"concurrent/{threadIndex}/{i}")
                    .WithPayload(BitConverter.GetBytes(i))
                    .WithQualityOfServiceLevel(qos)
                    .Build();

                await publisher.PublishAsync(message);
            }
        })).ToArray();

        await Task.WhenAll(tasks);

        // Allow the broker to deliver any in-flight messages to the subscriber.
        SpinWait.SpinUntil(() => receivedCount >= Threads * MessagesPerThread, TimeSpan.FromSeconds(30));

        Assert.IsFalse(disconnected, "Publisher must not disconnect during concurrent publishes.");
        Assert.IsTrue(publisher.IsConnected);
        Assert.AreEqual(Threads * MessagesPerThread, receivedCount);
    }

    sealed class KeepAliveTimeoutAdapterFactory : IMqttClientAdapterFactory
    {
        public KeepAliveTimeoutAdapter Adapter { get; private set; }

        public IMqttChannelAdapter CreateClientAdapter(MqttClientOptions options, MqttPacketInspector packetInspector, IMqttNetLogger logger)
        {
            Adapter = new KeepAliveTimeoutAdapter(options.ProtocolVersion, options.WriterBufferSize, options.WriterBufferSizeMax);
            return Adapter;
        }
    }

    sealed class KeepAliveTimeoutAdapter : IMqttChannelAdapter
    {
        int _connAckReturned;

        public KeepAliveTimeoutAdapter(MqttProtocolVersion protocolVersion, int writerBufferSize, int writerBufferSizeMax)
        {
            PacketFormatterAdapter = new MqttPacketFormatterAdapter(protocolVersion, new MqttBufferWriter(writerBufferSize, writerBufferSizeMax));
        }

        public long BytesReceived { get; }

        public long BytesSent { get; }

        public X509Certificate2 ClientCertificate { get; }

        public EndPoint RemoteEndPoint { get; } = new DnsEndPoint("localhost", 1883);

        public EndPoint LocalEndPoint { get; } = new DnsEndPoint("localhost", 0);

        public bool IsSecureConnection { get; }

        public MqttPacketFormatterAdapter PacketFormatterAdapter { get; }

        public TaskCompletionSource PingRequestReceived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ConnectAsync(CancellationToken cancellationToken)
        {
            return CompletedTask.Instance;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken)
        {
            return CompletedTask.Instance;
        }

        public void Dispose()
        {
        }

        public async Task<MqttPacket> ReceivePacketAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _connAckReturned, 1) == 0)
            {
                return new MqttConnAckPacket
                {
                    ReturnCode = MqttConnectReturnCode.ConnectionAccepted
                };
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }

        public void ResetStatistics()
        {
        }

        public Task SendPacketAsync(MqttPacket packet, CancellationToken cancellationToken)
        {
            if (packet is MqttPingReqPacket)
            {
                PingRequestReceived.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return CompletedTask.Instance;
        }
    }
}
