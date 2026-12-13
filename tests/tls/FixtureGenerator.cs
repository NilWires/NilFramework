// Desktop-only generator: ephemeral model keys, never device credentials.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.IO;
var serverName=args.Length>1?args[1]:"nilframework.test";
var output=args[0];Directory.CreateDirectory(output);
using var rootKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
var rootRequest=new CertificateRequest("CN=NilFramework model root",rootKey,HashAlgorithmName.SHA256);
rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign|X509KeyUsageFlags.CrlSign,true));
rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey,false));
var before=new DateTimeOffset(2025,1,1,0,0,0,TimeSpan.Zero);var after=new DateTimeOffset(2030,1,1,0,0,0,TimeSpan.Zero);
using var root=rootRequest.CreateSelfSigned(before,after);
using var leafKey=RSA.Create(2048);
X509Certificate2 IssueLeaf(string purpose,bool critical){
 var request=new CertificateRequest("CN="+serverName,leafKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
 request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
 request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature,true));
 var names=new SubjectAlternativeNameBuilder();names.AddDnsName(serverName);request.CertificateExtensions.Add(names.Build());
 request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid(purpose)},critical));
 return request.Create(root.SubjectName,X509SignatureGenerator.CreateForECDsa(rootKey),before.AddDays(1),after.AddDays(-1),RandomNumberGenerator.GetBytes(16));
}
using var leaf=IssueLeaf("1.3.6.1.5.5.7.3.1",false);
using var clientOnly=IssueLeaf("1.3.6.1.5.5.7.3.2",false);
using var critical=IssueLeaf("1.3.6.1.5.5.7.3.1",true);
File.WriteAllBytes(Path.Combine(output,"root.der"),root.Export(X509ContentType.Cert));
File.WriteAllBytes(Path.Combine(output,"leaf.der"),leaf.Export(X509ContentType.Cert));
File.WriteAllBytes(Path.Combine(output,"leaf-key.der"),leafKey.ExportRSAPrivateKey());
File.WriteAllBytes(Path.Combine(output,"leaf-client-only.der"),clientOnly.Export(X509ContentType.Cert));
File.WriteAllBytes(Path.Combine(output,"leaf-critical.der"),critical.Export(X509ContentType.Cert));
using var validation=new X509Chain();validation.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;validation.ChainPolicy.CustomTrustStore.Add(root);validation.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;validation.ChainPolicy.DisableCertificateDownloads=true;validation.ChainPolicy.VerificationTime=new DateTime(2026,11,19,0,0,0,DateTimeKind.Utc);validation.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
if(!validation.Build(leaf) || validation.Build(clientOnly) || !validation.Build(critical))throw new Exception("Desktop certificate-purpose oracle mismatch");
Console.WriteLine("Generated ephemeral TLS model CA, DNS leaf and key");
