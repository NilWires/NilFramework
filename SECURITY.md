# Security

NilFramework is under active development and has had no security review.
The network functions are experimental; see
[status and known limits](docs/reference/status.md) before using them outside
a test network.

## Reporting a vulnerability

Please do not open a public issue for a vulnerability. Use the private
report form of this repository: **Security**, then **Report a vulnerability**.
Describe what is affected, how to reproduce it, and the commit or package
version you used.

There is no fixed response time yet. Fixes are made on the main branch;
earlier preview packages are not updated.

## Scope

In scope: the compiler, the runtime, the framework libraries, the device
tool and the VS Code extension in this repository.

Out of scope: vendor SDKs, BearSSL and other pinned third-party sources
(report those to their projects), and attacks that need physical access to a
board. Firmware built with NilFramework is not protected against someone
with a programmer.
