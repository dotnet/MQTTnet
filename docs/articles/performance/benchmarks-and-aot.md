---
title: Performance, Memory Architecture & NativeAOT in MQTTnet
description: Learn how MQTTnet achieves high throughput with low allocations using Span<T>, Memory<T>, pooled buffers, NativeAOT compatibility, and BenchmarkDotNet.
---

# Benchmarks & NativeAOT

MQTTnet is engineered as a low-overhead, high-throughput messaging library for .NET servers, IoT gateways, and resource-constrained edge devices.

## Performance Architecture

- **Low-allocation packet pipeline:** Packet reading, writing, and topic matching leverage `Span<T>`, `ReadOnlyMemory<T>`, `ReadOnlySequence<byte>`, and pooled buffers (`ArrayPool<byte>`) to minimize GC pressure under high message rates.
- **Zero external dependencies:** The core `MQTTnet` client and `MQTTnet.Server` broker packages have no third-party NuGet dependencies, keeping binary size and attack surface minimal.
- **OS-tuned socket buffers:** `MqttClientTcpOptions.BufferSize` defaults to the operating system socket buffer sizes to avoid throttling large payloads.
- **In-process broker injection:** `MQTTnet.Server` lets host applications publish and intercept messages directly in memory without loopback sockets.

## NativeAOT & Trimming

All official MQTTnet v5 packages are marked `<IsAotCompatible>true</IsAotCompatible>` and work cleanly with `.NET 8` / `.NET 10` NativeAOT publishing (`PublishAot=true`) and IL trimming (`PublishTrimmed=true`):

```xml
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

> [!TIP]
> When using `MQTTnet.Server` retained message persistence with NativeAOT, pair `System.Text.Json` with a `JsonSerializerContext` source generator so serialization stays trim- and AOT-safe.

## Running the Benchmark Suite

MQTTnet ships a [BenchmarkDotNet](https://benchmarkdotnet.org/) suite under [Source/MQTTnet.Benchmarks](https://github.com/dotnet/MQTTnet/tree/master/Source/MQTTnet.Benchmarks) covering packet serialization/deserialization, buffer readers, topic filter matching, channel adapters, message delivery, and broker roundtrips.

Run it locally in Release mode:

```bash
dotnet run --project Source/MQTTnet.Benchmarks/MQTTnet.Benchmarks.csproj -c Release
```

For quick end-to-end client/server throughput testing on your own hardware, you can also run [Source/MQTTnet.TestApp](https://github.com/dotnet/MQTTnet/tree/master/Source/MQTTnet.TestApp).
