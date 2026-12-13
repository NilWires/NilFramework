namespace System.Net.Sockets;
// nanoFramework context-setup error vocabulary. Engine-specific negative
// handshake codes remain provider diagnostics, not these byte-sized values.
public enum SslError:byte{None=0,NoFreeContext=1,OutOfMemory=2,DrbgSeedFailed=3,ConfigDefaultsFailed=4,UnsupportedProtocolVersion=5,PrivateKeyParseFailed=6,CertificateParseFailed=7,OwnCertConfigFailed=8,SetupFailed=9,HandshakeBadContext=10,HandshakeSetHostname=11,HandshakeCertVerifyFailed=12,HandshakeFailed=13}
