# Projects and builds

## Project files

The wizard creates a normal C# project plus two small descriptors:

| File | Purpose |
| --- | --- |
| `*.csproj` | Managed sources, entry point and selected SDK properties |
| `nilframework.project.json` | Identifies the project file in the folder |
| `nilframework.device.json` | Pins profile ID/version/revision, content hash, catalog and runtime ABI |
| `nilframework.local.props` | Machine-local SDK binding; ignored by Git |
| `Directory.Build.props` | Imports machine-local paths before .NET SDK evaluation |
| `GlobalUsings.cs` | Makes the chip's `Pins` constants available throughout the project |

`NilFrameworkEntryPoint` names the entry method: a static method that returns
`void` or `int` and takes no arguments, or `Main(string[] args)`, which
receives `null` because a device has no command line. A program written with
top-level statements sets `<OutputType>Exe</OutputType>` and
`<NilFrameworkEntryPoint>Program.&lt;Main&gt;$</NilFrameworkEntryPoint>`.

Commit the project and profile lock. The build restores a missing local props
file for the installed SDK. Generated native configuration and build products
belong in external output directories, not in the source project.

## Profiles and catalogs

A profile describes the chip, memory limits, board routes and permitted
connections. It contains data, not executable build scripts. The public
[board catalog](../../boards/registry/) lives in the NilFramework repository
and is updated independently of the extension. **Update Board Catalog** discovers additions without an
extension update. Additional catalogs can use authenticated private Git access.

The default is the bundled catalog, available without Git credentials or a network
connection. To opt into independent updates, set `nilframework.catalogUrl` to the
HTTPS clone URL of your published NilFramework repository (the catalog lives in
`boards/registry/`), or add private registries to `nilframework.catalogs`.
No other host is silently contacted as a fallback. HTTPS catalogs use Git Credential
Manager and must be accessible without an interactive sign-in during a command.

Projects pin an exact catalog commit and profile hash. Updating the available
catalog does not silently modify existing project locks. Verified cached
profiles work offline; a fresh cache restores the exact pinned revision.
New chip backends still require SDK support: a profile alone cannot implement a
new instruction set, driver or memory layout.

## Build modes and outputs

`auto` builds for the locked device. `model` builds and executes CPU-model code.
The legacy `model-arm` setting is accepted by device projects; `model-host` is
for legacy SDK projects and is rejected by the locked-device workflow.

Debug retains source information and supports debugging. RP2350 USB debugging
additionally instruments Debug code with safe points; Release omits the agent.
Optimized code may inline methods or remove variables.

Build reports identify inputs, profile, artifacts and hashes. Firmware ELF,
debug-map sidecars and load images are tied together. Failed builds, stale
sources, altered artifacts and model ELFs cannot be loaded as current firmware.
Each device build refreshes the machine-local SDK and Python bindings while
preserving other local properties. Reports pin the SDK content, project files (excluding IDE caches/logs), toolchain executables,
parent build configuration, evaluated imports and backend dependencies. Reports
from SDK versions without this input identity require a rebuild before loading.

RP2350 UF2 loading requires a serial-selected Picotool ROM query. The package and
physical Flash capacity must match the locked profile. This checks chip
compatibility, not the identity of every custom board with the same chip. The image is written by Picotool using the same serial, with readback verification
and execution requested; the drive-letter mapping is not used for writing. If a selected
device disappears, the extension requires explicit selection of a replacement.
Generic serial bridges also require explicit selection and an ESP chip query.

UF2 container size is not Flash consumption; consult linked section and memory
reservation reports. Reservations are not measured live-memory peaks.

When opening a parent folder such as `samples`, set `nilframework.project` to
the relative `.csproj` path. The extension uses that project's sibling device
descriptor and locked profile for build, pinout, loading and debugging. A selected
project that disagrees with its descriptor is rejected instead of falling back
to a different board. With several device-project workspace folders, select the
project explicitly.

## Managed heap

`NilFrameworkHeapBytes` and `NilFrameworkStackBytes` in the project set the
size of the managed heap and of the stack. Objects are not moved. The runtime
collects garbage when an eighth of the heap has been allocated since the last
collection, and when an allocation finds no room.

`<NilFrameworkStressGc>true</NilFrameworkStressGc>` collects before every
allocation instead. It is a test aid: a program that lost hold of an object
fails early and every time. It also makes every allocation many times slower,
so leave it `false` otherwise. Projects created by earlier versions of the
device tool carry `true`; change it there.

## Command-line workflow

Projects are created and built with the device tool, `nilframework-device`
(see [the device tool](debugging.md#the-device-tool) for how to start it).
Use your board ID, project folder and an output path outside the project and
the SDK:

```text
nilframework-device profiles
nilframework-device create --board nucleo-g491re --name DeviceApp --output D:/work/DeviceApp
nilframework-device doctor --project D:/work/DeviceApp
nilframework-device build --project D:/work/DeviceApp --output D:/build/DeviceApp-model --model
nilframework-device build --project D:/work/DeviceApp --output D:/build/DeviceApp-firmware
```

A board registry kept in a Git repository is used at one pinned commit:

```text
nilframework-device registry-fetch --registry-url <https url> --registry-commit <full commit>
nilframework-device create --board <id> --name DeviceApp --output D:/work/DeviceApp --registry-url <https url> --registry-commit <full commit>
```

Profiles from such a registry are validated as data before they are used, and
the project lock names the repository and the commit.

Missing build tools are installed into the NilFramework cache, each pinned
by hash or by commit; `PATH`, drivers and vendor license agreements are not
touched:

```text
nilframework-device prepare-tools --project D:/work/DeviceApp
nilframework-device prepare-tools --project D:/work/DeviceApp --model
```

The vendor part of a build is still done by Python programs that the tool
starts, so a Python 3 installation is needed once: `prepare-tools` creates
its own Python environment from it and saves that choice. Name the Python
with `"python"` in the tool settings file (`--tools`) when it is not on
`PATH`.

Building never requires a board. Connected boards are handled by a separate
program, `nilframework-device`: listing devices, loading a build, the debug
plan and console output. See [the device tool](debugging.md#the-device-tool).
Its `flash` requires a successful hardware build report and `--execute`; omit
execution to inspect a plan first. Logs, tool caches and output folders are
kept outside the project.

## Networking (experimental, ESP32-C6 only)

A project for an ESP32-C6 board that sets

```xml
<NilFrameworkNetwork>true</NilFrameworkNetwork>
```

is built with the Wi-Fi station, the TCP/IP stack and the socket, DNS and
interface providers, and they are started before `Main`. The application then
joins a network with `System.Device.Wifi.WifiAdapter.Connect` and reads its
address from `System.Net.NetworkInformation.NetworkInterface`. Credentials
are kept in RAM only.

What has run on a board so far is joining a network, TCP as a client and as
a server, a DNS lookup, SNTP, a TLS client connection, HTTP requests and MQTT sessions. While `Connect`, `Accept`, `Send`,
`Receive` or `WifiAdapter.Connect` waits, timers and events of the application
keep running; the call itself returns only when it is done, so give
`ReceiveTimeout` a value. Closing the socket from a timer ends a wait. A DNS
lookup waits the same way; it asks for the IPv4 and for the IPv6 address of
the name and returns what it got, IPv4 first. Any of these calls made inside
a timer or event handler still holds everything until it returns. See [status](../reference/status.md). The image grows from about
0.15 MB to about 1 MB. Other platforms refuse the property.

The clock starts unset after every reset (`DateTime.UtcNow` is in 1970).
`nanoFramework.Networking.Sntp` sets it from the network:

```csharp
Sntp.Start();                 // now, then once an hour; may be called before the network is joined
bool set = Sntp.UpdateNow();  // or one request, waiting for the answer
```

`Sntp.IsSynchronized` tells whether a server has answered. The servers are
`Sntp.Server1` and `Sntp.Server2`, by default two of `pool.ntp.org`. The
exchange never waits for the server inside a call. The periodic update runs
from a timer, so its name lookup holds the application: 20 to 50 ms, about a
second when the network is not there yet.

A program with networking, TLS and SNTP can pass the compiler's default budget
of 256 methods; the build then names the limit. Raise it in the project:
`<NilFrameworkMaxMethods>1024</NilFrameworkMaxMethods>`.

### TLS client

```xml
<NilFrameworkTls>true</NilFrameworkTls>
```

together with `NilFrameworkNetwork` adds a TLS 1.2 client:
`System.Net.Security.SslStream` over a connected socket.

- The engine is BearSSL, compiled from its sources. `prepare-tools` for an
  ESP32 board downloads them at the pinned commit; if that download fails,
  the setup goes on and says so under `warnings`. To use your own copy, clone
  `https://www.bearssl.org/git/BearSSL` at commit
  `7bea48e5e850ab4cafbe68d3765cdaba13a86d6f` and name the folder as the tool
  `bearssl` (in the file given with `--tools`, or in the saved tool
  settings). Other commits and changed sources are refused.
- The application gives the certificate it trusts for each connection:
  `AuthenticateAsClient(host, null, authority, SslProtocols.Tls12)`. There is
  no certificate store.
- Set the clock before the first connection, with `Sntp` (above) or
  `nanoFramework.Runtime.Native.Rtc.SetSystemTime`: certificates are
  checked against it, and without a clock every connection is refused.
- One TLS connection at a time. Waiting for the peer does not hold the
  application, in the handshake or in `Read`. The computations of the
  handshake do: about 0.2 s at a time with a server in a local network,
  1.4 s for the certificate chain of a public server.

The image grows by about 0.3 MB.

### HTTP client

```xml
<NilFrameworkHttp>true</NilFrameworkHttp>
```

adds `System.Net.HttpWebRequest` and `System.Net.Http.HttpClient`. It needs
`NilFrameworkNetwork`, and `NilFrameworkTls` for `https` addresses.

- The client is the client part of nanoFramework's System.Net.Http (MIT) at
  a pinned commit. The first build downloads its sources from GitHub into the
  NilFramework cache of the user, checks them against the hashes recorded in
  the SDK and prepares them in `obj/nilframework-http` of the project. Build
  once with the device tool before the editor knows the types.
- For `https`, give the authority and the protocol:
  `request.HttpsAuthentCert = authority; request.SslProtocols = SslProtocols.Tls12;`
  (the same two properties on `HttpClient`). The host must be a name, not an
  address, and the clock must be set.
- Give the application more memory than the defaults of a small project:
  `<NilFrameworkStackBytes>32768</NilFrameworkStackBytes>` for `https` (16 KB
  overflows in the TLS engine), and
  `<NilFrameworkHeapBytes>65536</NilFrameworkHeapBytes>` for `HttpClient`
  (`HttpWebRequest` alone works with 32768).
- A redirect is returned to the application, not followed. A status such as
  404 is a response, not an exception.
- Dispose the response and the request; nothing is finalized automatically.

The client is large. A Debug image with TLS and HTTP is 2.4 MB of the 3 MB
application partition, about 0.9 MB more than without HTTP; the same program
built for Release is 1.3 MB.

### MQTT client

```xml
<NilFrameworkMqtt>true</NilFrameworkMqtt>
```

adds an MQTT 3.1.1 client with the names of the nanoFramework client:

```csharp
var client = new MqttClient("broker.example", 8883, true, authority, null, MqttSslProtocols.TLSv1_2);
client.MqttMsgPublishReceived += (sender, e) => { /* e.Topic, e.Message */ };
client.ConnectionClosed += (sender, e) => { /* connect and subscribe again */ };
client.Connect("device-1", "user", "password", true, 60);
client.Subscribe(new[] { "home/+/set" }, new[] { MqttQoSLevel.AtLeastOnce });
client.Publish("home/kitchen/state", payload, null, null, MqttQoSLevel.AtLeastOnce, false);
```

- `new MqttClient(host)` is a plain connection on port 1883. Over TLS the
  rules of the TLS client apply: `NilFrameworkTls`, a host name, the clock,
  the authority.
- The client works from a scheduler timer: it reads the broker's messages,
  sends an unacknowledged message again after 10 s (three attempts) and keeps
  the connection alive. Let the scheduler run; events arrive from it.
- `Connect` returns the broker's code; a network or TLS failure is a
  `MqttConnectionException`. `MqttMsgPublished` tells for each message
  whether the broker took it.
- It does not reconnect by itself. After `ConnectionClosed` connect and
  subscribe again; `LastError` tells why the connection ended.
- QoS 0, 1 and 2. No MQTT 5, no client certificate, at most 16
  unacknowledged messages at a time, packets up to 64 KiB.

A Debug image with TLS and MQTT is 1.8 MB, a Release image 1.2 MB.
