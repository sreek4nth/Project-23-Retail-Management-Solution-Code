namespace BoutiquePOS.Domain.Interfaces;

// Wraps ASP.NET Data Protection so IntegrationCredential.EncryptedValue is never
// stored or logged in plaintext.
public interface ICredentialEncryptionService
{
    string Encrypt(string plaintext);
    string Decrypt(string ciphertext);
}
