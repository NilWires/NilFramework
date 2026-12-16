using System.Text.Json;
using System.Text.RegularExpressions;

namespace NilFramework.Device;

/// <summary>
/// Validation of a board profile as data. A profile may come from a registry outside the SDK,
/// so nothing in it is trusted: the schema is closed, every string of the hardware description
/// is limited to plain data characters, and the chip, memory and pin claims must agree with
/// what the SDK's build backends are qualified for. A profile never carries code.
/// Wrong types are refused; the check never converts a value to make it fit.
/// </summary>
internal static partial class ProfileCheck
{
    private static readonly string[] Connections =
    [
        "stlink-swd",
        "jlink-swd",
        "uf2",
        "usb-agent",
        "esp-usb-jtag",
        "esp-rom-uart",
    ];
    private static readonly HashSet<string> Signals =
    [
        "VDD",
        "E5V",
        "BOOT0",
        "GND",
        "AGND",
        "NC",
        "IOREF",
        "NRST",
        "3V3",
        "5V",
        "VIN",
        "VBAT",
        "VREFP",
        "5V_USB_CHGR",
    ];
    private static readonly HashSet<string> Keywords =
    [
        .. (
            "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern "
            + "false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref "
            + "return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while record required "
            + "file global var dynamic nint nuint"
        ).Split(' '),
    ];

    private static DeviceException Bad(string message) => new(message);

    private static void Require(bool test, string message)
    {
        if (!test)
            throw Bad(message);
    }

    private static JsonElement Field(JsonElement value, string name, string where = "profile")
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement found))
            throw Bad(where + ": missing " + name);
        return found;
    }

    private static string Text(JsonElement value, string where) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Bad(where + ": expected text");

    private static bool IsInteger(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out _)
        && !value.GetRawText().Contains('.')
        && !value.GetRawText().Contains('e', StringComparison.OrdinalIgnoreCase);

    private static long Integer(JsonElement value, string where) =>
        IsInteger(value) ? value.GetInt64() : throw Bad(where + ": expected integer");

    private static long Integer(JsonElement value, long low, long high, string where)
    {
        long number = Integer(value, where);
        return number >= low && number <= high ? number : throw Bad($"{where}: expected integer {low}..{high}");
    }

    private static List<JsonElement> Items(JsonElement value, string where) =>
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : throw Bad(where + ": expected array");

    private static HashSet<string> Keys(JsonElement value, string where) =>
        value.ValueKind == JsonValueKind.Object
            ? value.EnumerateObject().Select(p => p.Name).ToHashSet()
            : throw Bad(where + ": expected object");

    private static bool Same(JsonElement left, JsonElement right) =>
        CanonicalJson.Bytes(left).AsSpan().SequenceEqual(CanonicalJson.Bytes(right));

    private static void Closed(
        JsonElement value,
        IEnumerable<string> allowed,
        string where,
        IEnumerable<string>? required = null
    )
    {
        HashSet<string> keys = Keys(value, where);
        Require(
            keys.IsSubsetOf(allowed),
            where + ": unknown keys " + string.Join(", ", keys.Except(allowed).Order(StringComparer.Ordinal))
        );
        Require(
            (required ?? []).All(keys.Contains),
            where + ": missing " + string.Join(", ", (required ?? []).Except(keys).Order(StringComparer.Ordinal))
        );
    }

    private static JsonElement Data(params string[] path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine([Sdk.Root, .. path])));
        return document.RootElement.Clone();
    }

    public static void Check(JsonElement profile)
    {
        string[] required =
        [
            "format",
            "id",
            "version",
            "revision",
            "platform",
            "chip",
            "memory",
            "hardware",
            "build",
            "connections",
        ];
        HashSet<string> keys = Keys(profile, "profile");
        keys.Remove("pinout");
        if (
            !keys.SetEquals(required)
            || !IsInteger(profile.GetProperty("format"))
            || profile.GetProperty("format").GetInt64() != 1
        )
            throw Bad("Unsupported device profile schema");
        if (profile.TryGetProperty("pinout", out _))
            Pinout(profile);
        foreach (string key in new[] { "id", "revision" })
            if (
                profile.GetProperty(key).ValueKind != JsonValueKind.String
                || !Name().IsMatch(profile.GetProperty(key).GetString()!)
            )
                throw Bad("Invalid " + key);
        string id = profile.GetProperty("id").GetString()!;
        if (
            profile.GetProperty("version").ValueKind != JsonValueKind.String
            || !SemanticVersion().IsMatch(profile.GetProperty("version").GetString()!)
        )
            throw Bad("Profile version must be immutable semver");
        string? platform =
            profile.GetProperty("platform").ValueKind == JsonValueKind.String
                ? profile.GetProperty("platform").GetString()
                : null;
        string? backend = platform switch
        {
            "RP2354" => "rp2350",
            "STM32" => "stm32",
            "ESP32" => "esp32c6",
            "NRF54L15" => "nrf54l15",
            _ => null,
        };
        JsonElement build = profile.GetProperty("build");
        if (
            backend is null
            || build.ValueKind != JsonValueKind.Object
            || !Keys(build, "build").SetEquals(["backend", "sourceProfile"])
            || build.GetProperty("backend").ValueKind != JsonValueKind.String
            || build.GetProperty("backend").GetString() != backend
            || build.GetProperty("sourceProfile").ValueKind != JsonValueKind.String
            || build.GetProperty("sourceProfile").GetString() != id
        )
            throw Bad("Unsupported profile backend");
        JsonElement hardware = profile.GetProperty("hardware"),
            memory = profile.GetProperty("memory");
        DataOnly(hardware, "");
        if (
            memory.ValueKind != JsonValueKind.Object
            || !Keys(memory, "memory").SetEquals(["flashBytes", "ramBytes"])
            || memory.EnumerateObject().Any(entry => !IsInteger(entry.Value) || entry.Value.GetInt64() <= 0)
        )
            throw Bad("Invalid memory bounds");
        long flashBytes = memory.GetProperty("flashBytes").GetInt64(),
            ramBytes = memory.GetProperty("ramBytes").GetInt64();
        JsonElement chip = profile.GetProperty("chip");

        if (platform is "STM32" or "ESP32")
        {
            Fixture(hardware);
            if (
                !Same(Field(hardware, "id", "hardware"), profile.GetProperty("id"))
                || !Same(Field(hardware, "platform", "hardware"), profile.GetProperty("platform"))
            )
                throw Bad("Hardware identity mismatch");
            JsonElement? known = KnownBoards()
                .Cast<JsonElement?>()
                .FirstOrDefault(row =>
                    Same(row!.Value.GetProperty("platform"), profile.GetProperty("platform"))
                    && Same(row.Value.GetProperty("chip"), chip)
                );
            if (known is null || !Same(Field(hardware, "chip", "hardware"), chip))
                throw Bad("MCU needs an SDK backend update");
            if (platform == "STM32")
            {
                foreach (
                    string key in new[] { "family", "define", "cpu", "ramBase", "ramBytes", "flashBytes", "clockHz" }
                )
                    if (!Same(Field(hardware, key, "hardware"), known.Value.GetProperty(key)))
                        throw Bad("Profile exceeds or changes qualified MCU capabilities: " + key);
                if (
                    flashBytes != known.Value.GetProperty("flashBytes").GetInt64()
                    || ramBytes != known.Value.GetProperty("ramBytes").GetInt64()
                )
                    throw Bad("Declared memory differs from qualified chip");
            }
            else if (ramBytes != 512 * 1024 || flashBytes != 8 * 1024 * 1024)
                throw Bad("This ESP backend currently qualifies 8 MiB C6 modules");
        }
        else if (platform == "RP2354")
        {
            Rp2350Board(hardware);
            if (
                flashBytes != Integer(Field(hardware, "flashBytes", "hardware"), "flashBytes")
                || ramBytes != 520 * 1024
            )
                throw Bad("RP2350 memory mismatch");
        }
        else
        {
            bool fixedLayout =
                chip.ValueKind == JsonValueKind.String
                && chip.GetString() == "nRF54L15"
                && hardware.ValueKind == JsonValueKind.Object
                && Keys(hardware, "hardware").SetEquals(["sourceProfile"])
                && hardware.GetProperty("sourceProfile").ValueKind == JsonValueKind.String
                && hardware.GetProperty("sourceProfile").GetString() == "nrf54l15dk"
                && flashBytes == 1524 * 1024
                && ramBytes == 256 * 1024;
            if (!fixedLayout)
                throw Bad("Unsupported nRF54 chip/Zephyr board layout");
        }

        JsonElement connections = profile.GetProperty("connections");
        if (
            connections.ValueKind != JsonValueKind.Array
            || connections.GetArrayLength() == 0
            || connections
                .EnumerateArray()
                .Any(entry =>
                    entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("kind", out JsonElement kind)
                    || kind.ValueKind != JsonValueKind.String
                    || !Connections.Contains(kind.GetString())
                )
        )
            throw Bad("Unsupported connection");
        if (
            connections
                .EnumerateArray()
                .Any(entry =>
                    entry.TryGetProperty("externalProbe", out JsonElement external)
                    && external.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                )
        )
            throw Bad("externalProbe must be a boolean");
    }

    /// <summary>Every string in the hardware description is plain data; only a description may be free text.</summary>
    private static void DataOnly(JsonElement value, string key)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty entry in value.EnumerateObject())
                    DataOnly(entry.Value, entry.Name);
                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in value.EnumerateArray())
                    DataOnly(item, key);
                break;
            case JsonValueKind.String when key != "description" && !DataToken().IsMatch(value.GetString()!):
                throw Bad("Profile contains non-data tokens");
        }
    }

    /// <summary>The boards the STM32 and ESP32 backends are qualified for.</summary>
    private static List<JsonElement> KnownBoards()
    {
        JsonElement boards = Data("boards", "peripherals", "catalog.json").GetProperty("boards");
        var rows = new List<JsonElement>();
        foreach (JsonProperty entry in boards.EnumerateObject())
        {
            if (entry.Name != "nucleo-g491re")
            {
                rows.Add(entry.Value);
                continue;
            }
            // This board has one editable source; the catalog only points at it.
            if (
                !Keys(entry.Value, "catalog").SetEquals(["source"])
                || entry.Value.GetProperty("source").GetString() != "boards/nucleo-g491re.json"
            )
                throw Bad("G491 catalog must reference the unified board source");
            rows.Add(Data("boards", "nucleo-g491re.json").GetProperty("hardware"));
        }
        return rows;
    }

    /// <summary>The pins and DMA channels a STM32 or ESP32 board description claims.</summary>
    private static void Fixture(JsonElement row)
    {
        string platform = Text(Field(row, "platform", "hardware"), "platform");
        if (platform is not ("STM32" or "ESP32"))
            throw Bad("Unsupported platform");
        JsonElement spi = Field(row, "spi", "hardware"),
            i2c = Field(row, "i2c", "hardware"),
            adc = Field(row, "adc", "hardware"),
            uart = Field(row, "uart", "hardware");
        List<JsonElement> claims =
        [
            .. Items(Field(row, "gpio", "hardware"), "gpio"),
            .. Items(Field(spi, "pins", "spi"), "spi.pins"),
            .. Items(Field(i2c, "pins", "i2c"), "i2c.pins"),
            Field(adc, "pin", "adc"),
            Field(Field(row, "pwm", "hardware"), "pin", "pwm"),
            .. Items(Field(uart, "pins", "uart"), "uart.pins"),
        ];
        foreach (JsonElement pin in claims)
        {
            if (platform == "STM32")
            {
                if (pin.ValueKind != JsonValueKind.String || !McuPin().IsMatch(pin.GetString()!))
                    throw Bad("Invalid MCU pin " + pin.GetRawText());
            }
            else if (!IsInteger(pin) || pin.GetInt64() is < 0 or > 23)
                throw Bad("Invalid C6 application GPIO");
        }
        List<string> names = claims.Select(pin => pin.GetRawText()).ToList();
        if (names.Distinct().Count() != names.Count)
            throw Bad("Conflicting fixture pins");
        // Names of pins and DMA channels are single values, never nested data.
        static string Scalar(JsonElement value, string where) =>
            value.ValueKind == JsonValueKind.String || IsInteger(value)
                ? value.GetRawText()
                : throw Bad(where + ": expected a name or a number");
        if (
            Items(Field(row, "reserved", "hardware"), "reserved")
                .Select(pin => Scalar(pin, "reserved"))
                .ToList()
                .Any(names.Contains)
        )
            throw Bad("Fixture uses reserved board pins");
        List<string> channels =
        [
            .. Items(Field(spi, "dma", "spi"), "spi.dma").Select(channel => Scalar(channel, "spi.dma")),
            .. Items(Field(i2c, "dma", "i2c"), "i2c.dma").Select(channel => Scalar(channel, "i2c.dma")),
        ];
        if (channels.Distinct().Count() != channels.Count)
            throw Bad("DMA resource conflict");
        if (platform != "ESP32")
            return;
        bool Is(JsonElement value, string text) => value.ValueKind == JsonValueKind.String && value.GetString() == text;
        bool One(JsonElement value) => IsInteger(value) && value.GetInt64() == 1;
        if (
            !Is(Field(spi, "instance", "spi"), "SPI2")
            || !One(Field(spi, "busId", "spi"))
            || !One(Field(i2c, "busId", "i2c"))
            || !Is(Field(uart, "instance", "uart"), "UART1")
        )
            throw Bad("C6 fixture reserves flash SPI and uses nanoFramework public bus IDs 1/1");
        JsonElement channel = Field(adc, "channel", "adc");
        if (
            !IsInteger(channel)
            || adc.GetProperty("pin").GetInt64() != channel.GetInt64()
            || channel.GetInt64() is < 0 or > 6
        )
            throw Bad("Invalid C6 ADC1 route");
    }

    private static string Identifier(JsonElement value, string where)
    {
        string? name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return name is not null && name.Length <= 64 && CIdentifier().IsMatch(name) && !Keywords.Contains(name)
            ? name
            : throw Bad(where + ": invalid C/C# identifier");
    }

    private static void UniqueNames(IEnumerable<JsonElement> names, string where, params string[] forbidden)
    {
        var seen = new HashSet<string>();
        HashSet<string> reserved = forbidden.Select(name => name.ToLowerInvariant()).ToHashSet();
        foreach (JsonElement entry in names)
        {
            string name = Identifier(entry, where),
                key = name.ToLowerInvariant();
            Require(seen.Add(key) && !reserved.Contains(key), where + ": duplicate/reserved name " + name);
        }
    }

    private static JsonElement NameOf(string name) => JsonSerializer.SerializeToElement(name);

    /// <summary>An RP2350 board description: which GPIOs are exposed, reserved and claimed by buses and devices.</summary>
    private static void Rp2350Board(JsonElement board)
    {
        string[] keys =
        [
            "schemaVersion",
            "id",
            "kind",
            "description",
            "chip",
            "package",
            "crystalHz",
            "flashBytes",
            "exposed",
            "reserved",
            "gpio",
            "aliases",
            "spi",
            "i2c",
            "timeouts",
        ];
        // The other schema version describes an STM32 board for an older generator; it is not a profile of this platform.
        Require(
            board.ValueKind == JsonValueKind.Object
                && board.TryGetProperty("schemaVersion", out JsonElement schema)
                && IsInteger(schema)
                && schema.GetInt64() == 1,
            "Unsupported schemaVersion"
        );
        Closed(board, [.. keys, "flashPart"], "board", keys);
        JsonElement id = board.GetProperty("id"),
            kind = board.GetProperty("kind"),
            description = board.GetProperty("description"),
            chipName = board.GetProperty("chip");
        Require(id.ValueKind == JsonValueKind.String && BoardId().IsMatch(id.GetString()!), "Invalid board ID");
        Require(
            kind.ValueKind == JsonValueKind.String && kind.GetString() is "generic" or "example" or "board",
            "Invalid kind"
        );
        Require(
            description.ValueKind == JsonValueKind.String && description.GetString()!.Length <= 512,
            "Invalid description"
        );
        Require(
            chipName.ValueKind == JsonValueKind.String && chipName.GetString() is "RP2354" or "RP2350",
            "Unsupported chip"
        );
        JsonElement chip = Data("boards", "chips", chipName.GetString()!.ToLowerInvariant() + ".json");
        JsonElement package = board.GetProperty("package");
        Require(
            package.ValueKind == JsonValueKind.String
                && chip.GetProperty("packages").TryGetProperty(package.GetString()!, out JsonElement packageData),
            "Unsupported package"
        );
        long count = chip.GetProperty("packages").GetProperty(package.GetString()!).GetProperty("gpioCount").GetInt64();
        bool Listed(JsonElement value, string list) =>
            IsInteger(value)
            && chip.GetProperty(list).EnumerateArray().Any(allowed => allowed.GetInt64() == value.GetInt64());
        Require(Listed(board.GetProperty("crystalHz"), "crystalHz"), "Unsupported crystalHz (current backend: 12MHz)");
        Require(Listed(board.GetProperty("flashBytes"), "flashBytes"), "Unsupported flashBytes for selected chip");
        if (chip.TryGetProperty("flashParts", out JsonElement parts))
        {
            Require(
                board.TryGetProperty("flashPart", out JsonElement part)
                    && part.ValueKind == JsonValueKind.String
                    && parts.TryGetProperty(part.GetString()!, out JsonElement partData)
                    && partData.GetProperty("bytes").GetInt64() == board.GetProperty("flashBytes").GetInt64(),
                "RP2350 requires a supported external flashPart whose size is flashBytes"
            );
        }
        else
            Require(
                !board.TryGetProperty("flashPart", out _),
                "flashPart is only supported for external-flash RP2350 profiles"
            );

        long Pin(JsonElement value, string where)
        {
            if (
                value.ValueKind == JsonValueKind.String
                && GpioName().IsMatch(value.GetString()!)
                && long.TryParse(value.GetString()![4..], out long named)
            )
                return named >= 0 && named < count ? named : throw Bad($"{where}: expected integer 0..{count - 1}");
            return Integer(value, 0, count - 1, where);
        }
        List<long> exposed = Items(board.GetProperty("exposed"), "exposed")
            .Select(value => Pin(value, "exposed"))
            .ToList();
        Require(exposed.Distinct().Count() == exposed.Count, "Duplicate exposed GPIO");
        Require(board.GetProperty("reserved").ValueKind == JsonValueKind.Object, "reserved must be object");
        var reserved = new Dictionary<long, string>();
        foreach (JsonProperty entry in board.GetProperty("reserved").EnumerateObject())
        {
            // A reserved GPIO is named "GPIO5" or "5".
            long pin =
                entry.Name.StartsWith("GPIO", StringComparison.Ordinal) ? Pin(NameOf(entry.Name), "reserved")
                : entry.Name.Length > 0
                && entry.Name.All(char.IsAsciiDigit)
                && long.TryParse(entry.Name, out long number)
                    ? Pin(JsonSerializer.SerializeToElement(number), "reserved")
                : throw Bad("reserved: expected a GPIO");
            Require(!reserved.ContainsKey(pin), "Duplicate reserved GPIO");
            Require(
                entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString()!.Trim().Length > 0,
                "Reserved GPIO needs owner/reason"
            );
            reserved[pin] = entry.Value.GetString()!;
        }
        var claims = new Dictionary<long, string>();
        long Claim(JsonElement value, string role)
        {
            long pin = Pin(value, role);
            Require(exposed.Contains(pin), $"{role}: GPIO{pin} not exposed");
            Require(!reserved.ContainsKey(pin), $"{role}: GPIO{pin} reserved");
            Require(!claims.ContainsKey(pin), $"{role}: GPIO{pin} conflicts with {claims.GetValueOrDefault(pin)}");
            claims[pin] = role;
            return pin;
        }
        JsonElement gpio = board.GetProperty("gpio"),
            aliases = board.GetProperty("aliases");
        Require(
            gpio.ValueKind == JsonValueKind.Object && aliases.ValueKind == JsonValueKind.Object,
            "gpio/aliases must be objects"
        );
        UniqueNames(
            [
                .. gpio.EnumerateObject().Select(entry => NameOf(entry.Name)),
                .. aliases.EnumerateObject().Select(entry => NameOf(entry.Name)),
            ],
            "pins",
            "Pins"
        );
        foreach (JsonProperty entry in gpio.EnumerateObject())
            Claim(entry.Value, "gpio." + entry.Name);

        foreach (string family in new[] { "spi", "i2c" })
        {
            bool isSpi = family == "spi";
            List<JsonElement> buses = Items(board.GetProperty(family), family);
            UniqueNames(
                buses
                    .Where(bus => bus.ValueKind == JsonValueKind.Object)
                    .Select(bus => bus.TryGetProperty("name", out JsonElement name) ? name : default),
                family,
                isSpi ? "Spi" : "I2c",
                "BusId",
                "Sck",
                "Mosi",
                "Miso",
                "Sda",
                "Scl",
                "FrequencyHz",
                "Speed"
            );
            var controllers = new HashSet<long>();
            foreach (JsonElement bus in buses)
            {
                string[] busKeys = isSpi
                    ? ["name", "controller", "sck", "mosi", "miso", "devices"]
                    : ["name", "controller", "sda", "scl", "frequencyHz", "internalPullups", "devices"];
                Closed(bus, busKeys, family, busKeys);
                string name = Identifier(bus.GetProperty("name"), family);
                long controller = Integer(bus.GetProperty("controller"), 0, 1, family + ".controller");
                Require(controllers.Add(controller), family + ": duplicate controller; declare shared bus once");
                foreach (
                    (string signal, long function) in isSpi
                        ? new[] { ("sck", 2L), ("mosi", 3L), ("miso", 0L) }
                        : [("sda", 0L), ("scl", 1L)]
                )
                {
                    if (isSpi && signal == "miso" && bus.GetProperty(signal).ValueKind == JsonValueKind.Null)
                        continue;
                    long pin = Claim(bus.GetProperty(signal), $"{family}.{name}.{signal}");
                    long actual = isSpi ? (pin >> 3) & 1 : (pin >> 1) & 1;
                    Require(
                        actual == controller && (isSpi ? pin & 3 : pin & 1) == function,
                        $"{family}.{name}.{signal}: GPIO{pin} cannot perform selected controller/function"
                    );
                }
                if (!isSpi)
                {
                    JsonElement frequency = bus.GetProperty("frequencyHz");
                    Require(
                        IsInteger(frequency) && frequency.GetInt64() is 100000 or 400000,
                        "I2C frequencyHz must be 100000/400000"
                    );
                    Require(
                        bus.GetProperty("internalPullups").ValueKind is JsonValueKind.True or JsonValueKind.False,
                        "internalPullups must be boolean"
                    );
                }
                List<JsonElement> devices = Items(bus.GetProperty("devices"), family + ".devices");
                UniqueNames(
                    devices
                        .Where(device => device.ValueKind == JsonValueKind.Object)
                        .Select(device =>
                            device.TryGetProperty("name", out JsonElement deviceName) ? deviceName : default
                        ),
                    family + ".devices",
                    name,
                    "ChipSelect",
                    "ClockFrequency",
                    "Mode",
                    "DataBitLength",
                    "Address",
                    "BusId",
                    "FrequencyHz",
                    "Speed",
                    "Sck",
                    "Mosi",
                    "Miso",
                    "Sda",
                    "Scl",
                    "InternalPullups"
                );
                var addresses = new HashSet<long>();
                foreach (JsonElement device in devices)
                {
                    string[] deviceKeys = isSpi ? ["name", "cs", "clockHz", "mode", "bits"] : ["name", "address"];
                    Closed(device, deviceKeys, family + ".device", deviceKeys);
                    if (isSpi)
                    {
                        JsonElement select = device.GetProperty("cs");
                        if (IsInteger(select) && select.GetInt64() == -1)
                            Require(devices.Count == 1, "No-CS device cannot share SPI bus");
                        else
                            Claim(select, $"spi.{name}.{Text(device.GetProperty("name"), "device name")}.cs");
                        Integer(device.GetProperty("clockHz"), 1, 50000000, "SPI clockHz");
                        Integer(device.GetProperty("mode"), 0, 3, "SPI mode");
                        Require(
                            IsInteger(device.GetProperty("bits")) && device.GetProperty("bits").GetInt64() is 8 or 16,
                            "SPI bits must be 8/16"
                        );
                    }
                    else
                        Require(
                            addresses.Add(Integer(device.GetProperty("address"), 8, 119, "I2C 7-bit address")),
                            "Duplicate I2C address on " + name
                        );
                }
            }
        }
        foreach (JsonProperty alias in aliases.EnumerateObject())
            Require(
                alias.Value.ValueKind == JsonValueKind.String
                    && (
                        gpio.TryGetProperty(alias.Value.GetString()!, out _)
                        || claims.ContainsValue(alias.Value.GetString()!)
                    ),
                "Alias must name a gpio or declared signal role: " + alias.Name
            );
        Closed(board.GetProperty("timeouts"), ["spiUs", "i2cUs"], "timeouts", ["spiUs", "i2cUs"]);
        foreach (JsonProperty timeout in board.GetProperty("timeouts").EnumerateObject())
            Integer(timeout.Value, 1, 2147483647, "timeout");
    }

    /// <summary>A connector map: every header, the signal on each contact, and where the map comes from.</summary>
    private static void Pinout(JsonElement profile)
    {
        JsonElement map = profile.GetProperty("pinout");
        if (
            map.ValueKind != JsonValueKind.Object
            || !Keys(map, "pinout").SetEquals(["format", "boardRevision", "orientation", "sources", "notes", "headers"])
            || !IsInteger(map.GetProperty("format"))
            || map.GetProperty("format").GetInt64() != 1
        )
            throw Bad("Invalid pinout schema");
        void Plain(JsonElement value)
        {
            if (
                value.ValueKind != JsonValueKind.String
                || value.GetString()!.Length > 2048
                || value.GetString()!.Any(character => character < 32)
            )
                throw Bad("Invalid pinout text");
        }
        void PlainText(string value)
        {
            if (value.Length > 2048 || value.Any(character => character < 32))
                throw Bad("Invalid pinout text");
        }
        Plain(map.GetProperty("boardRevision"));
        Plain(map.GetProperty("orientation"));
        JsonElement sources = map.GetProperty("sources");
        if (sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0)
            throw Bad("Pinout needs provenance");
        foreach (JsonElement source in sources.EnumerateArray())
        {
            if (
                source.ValueKind != JsonValueKind.Object
                || !Keys(source, "source").SetEquals(["title", "url"])
                || source.GetProperty("url").ValueKind != JsonValueKind.String
                || !SourceUrl().IsMatch(source.GetProperty("url").GetString()!)
            )
                throw Bad("Invalid pinout source");
            Plain(source.GetProperty("title"));
        }
        JsonElement notes = map.GetProperty("notes");
        if (notes.ValueKind != JsonValueKind.Object)
            throw Bad("Invalid pinout notes");
        foreach (JsonProperty note in notes.EnumerateObject())
        {
            PlainText(note.Name);
            Plain(note.Value);
        }
        JsonElement headers = map.GetProperty("headers");
        if (headers.ValueKind != JsonValueKind.Array || headers.GetArrayLength() is < 1 or > 32)
            throw Bad("Invalid headers");
        var sizes = new Dictionary<string, int>();
        foreach (JsonElement header in headers.EnumerateArray())
        {
            if (header.ValueKind != JsonValueKind.Object)
                throw Bad("Invalid header schema");
            HashSet<string> keys = Keys(header, "header");
            keys.Remove("labels");
            if (!keys.SetEquals(["id", "description", "columns", "reverse", "signals"]))
                throw Bad("Invalid header schema");
            JsonElement id = header.GetProperty("id"),
                columns = header.GetProperty("columns"),
                signals = header.GetProperty("signals");
            if (
                id.ValueKind != JsonValueKind.String
                || !ConnectorId().IsMatch(id.GetString()!)
                || sizes.ContainsKey(id.GetString()!)
            )
                throw Bad("Duplicate/invalid connector");
            Plain(header.GetProperty("description"));
            if (
                !IsInteger(columns)
                || columns.GetInt64() is not (1 or 2)
                || header.GetProperty("reverse").ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            )
                throw Bad("Invalid connector layout");
            if (
                signals.ValueKind != JsonValueKind.Array
                || signals.GetArrayLength() is < 1 or > 128
                || signals.GetArrayLength() % columns.GetInt64() != 0
            )
                throw Bad("Invalid connector contacts");
            foreach (JsonElement signal in signals.EnumerateArray())
                if (
                    signal.ValueKind != JsonValueKind.String
                    || !signal.GetString()!.Split('/').All(part => Signals.Contains(part) || McuPin().IsMatch(part))
                )
                    throw Bad("Invalid connector signal");
            if (header.TryGetProperty("labels", out JsonElement labels))
            {
                if (labels.ValueKind != JsonValueKind.Array || labels.GetArrayLength() != signals.GetArrayLength())
                    throw Bad("Header label count mismatch");
                foreach (JsonElement label in labels.EnumerateArray())
                    Plain(label);
            }
            sizes[id.GetString()!] = signals.GetArrayLength();
        }
        if (
            profile.GetProperty("id").ValueKind != JsonValueKind.String
            || profile.GetProperty("id").GetString() != "nucleo-g491re"
        )
            return;
        var expected = new Dictionary<string, int>
        {
            ["CN7"] = 38,
            ["CN10"] = 38,
            ["CN5"] = 10,
            ["CN6"] = 8,
            ["CN8"] = 6,
            ["CN9"] = 8,
        };
        if (sizes.Count != expected.Count || expected.Any(entry => sizes.GetValueOrDefault(entry.Key) != entry.Value))
            throw Bad("Incomplete NUCLEO connector map");
        // Every MCU pin on a connector must exist in the 64-pin package.
        JsonElement ports = Data("boards", "chips", "stm32g491re.json")
            .GetProperty("packages")
            .GetProperty("LQFP64")
            .GetProperty("ports");
        foreach (JsonElement header in headers.EnumerateArray())
        foreach (JsonElement signal in header.GetProperty("signals").EnumerateArray())
        foreach (string pin in signal.GetString()!.Split('/').Where(part => McuPin().IsMatch(part)))
            if (
                (
                    (ports.TryGetProperty(pin[1].ToString(), out JsonElement mask) ? mask.GetInt64() : 0)
                    & (1L << int.Parse(pin[2..]))
                ) == 0
            )
                throw Bad("Unbonded connector GPIO");
    }

    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^[0-9]+\.[0-9]+\.[0-9]+\z")]
    private static partial Regex SemanticVersion();

    [GeneratedRegex(@"^[A-Za-z0-9_.:/,+ -]{0,300}\z")]
    private static partial Regex DataToken();

    [GeneratedRegex(@"^P[A-K](?:[0-9]|1[0-5])\z")]
    private static partial Regex McuPin();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*\z")]
    private static partial Regex CIdentifier();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,63}\z")]
    private static partial Regex BoardId();

    [GeneratedRegex(@"^GPIO[0-9]+\z")]
    private static partial Regex GpioName();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]{0,15}\z")]
    private static partial Regex ConnectorId();

    [GeneratedRegex("^https://[^\\s<>\"\\x00-\\x1f]+\\z")]
    private static partial Regex SourceUrl();
}
