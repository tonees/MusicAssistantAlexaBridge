using System.Security.Cryptography.X509Certificates;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IAlexaCertificateClient
{
    Task<X509Certificate2?> GetCertificateAsync(Uri uri, CancellationToken cancellationToken = default);
}
