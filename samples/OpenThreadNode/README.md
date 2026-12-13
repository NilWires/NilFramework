# ESP32-C6 Thread sensor/relay sample

OpenThread remains native in ESP-IDF. C# uses `NilFramework.Networking.OpenThreadNode`
with an explicit owner-context Poll and owned binary datagrams. GPIO/I2C use the
nanoFramework-compatible source API; no generated Board.* facade is involved.

Model/illustrative routes: relay GPIO10 active-high, I2C0 SDA6/SCL7, BH1750 0x23.
Protocol bytes: 0 off, 1 on, 2 read two raw sensor bytes. Reply goes to sender IPv6
address/port. Native socket port 61631. This is a minimal Thread/UDP application,
not Matter or a production relay protocol. The sample requires a commissioned
NVS dataset; it generates no default keys. Native enable gate defaults to zero.
