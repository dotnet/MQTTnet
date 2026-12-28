* Client: Late acknowledgement packets (PUBACK, PUBCOMP, SUBACK, UNSUBACK) for canceled or timed-out requests no longer trigger a protocol violation and tear down the connection (#2078, #2079)
* Client: Add support for SOCKS5 proxies (#2251, thanks to @koepalex)
* Client: Fixed keep alive ping send timeout disconnect handling (#2253, thanks to @suhashollakc)
* Server: Fixed exposing Topic Alias to clients (#2250, thanks to @suhashollakc)
* Client: `MqttClientTcpOptions.BufferSize` now defaults to the OS socket buffer sizes instead of a fixed 8 KB, which throttled large payload throughput (#2234)
* Server: Added support for shared subscriptions (#2316). `InterceptingSubscriptionAsync` is now also called for them and `TopicFilter.Topic` contains the full value (`$share/{group}/{filter}`), so please check existing topic based access rules
