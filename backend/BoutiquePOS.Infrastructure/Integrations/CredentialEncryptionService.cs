using BoutiquePOS.Domain.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace BoutiquePOS.Infrastructure.Integrations;

public class CredentialEncryptionService : ICredentialEncryptionService
{
    private const string Purpose = "BoutiquePOS.IntegrationCredentials.v1";
    private readonly IDataProtector _protector;

    public CredentialEncryptionService(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string Encrypt(string plaintext) => _protector.Protect(plaintext);

    public string Decrypt(string ciphertext) => _protector.Unprotect(ciphertext);
}
