using BoutiquePOS.Domain.Entities.Integrations;
using BoutiquePOS.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.ConfigureProvider;

public class ConfigureProvider_Handler : IRequestHandler<ConfigureProvider_Command, ConfigureProvider_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICredentialEncryptionService _encryption;

    public ConfigureProvider_Handler(
        IAppDbContext context, ITenantContext tenantContext, ICredentialEncryptionService encryption)
    {
        _context = context;
        _tenantContext = tenantContext;
        _encryption = encryption;
    }

    public async Task<ConfigureProvider_Response> Handle(ConfigureProvider_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var provider = await _context.IntegrationProviders
            .Include(p => p.Credentials)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.ProviderType == request.ProviderType, cancellationToken);

        if (provider is null)
        {
            provider = new IntegrationProvider
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProviderType = request.ProviderType,
                DisplayName = request.DisplayName,
                IsEnabled = request.IsEnabled
            };
            _context.IntegrationProviders.Add(provider);
        }
        else
        {
            provider.DisplayName = request.DisplayName;
            provider.IsEnabled = request.IsEnabled;
        }

        foreach (var (key, value) in request.Credentials)
        {
            var existingCredential = provider.Credentials.FirstOrDefault(c => c.CredentialKey == key);
            var encryptedValue = _encryption.Encrypt(value);

            if (existingCredential is null)
            {
                provider.Credentials.Add(new IntegrationCredential
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    IntegrationProviderId = provider.Id,
                    CredentialKey = key,
                    EncryptedValue = encryptedValue
                });
            }
            else
            {
                existingCredential.EncryptedValue = encryptedValue;
            }
        }

        await _context.SaveChangesAsync(cancellationToken);

        return new ConfigureProvider_Response(provider.Id, provider.ProviderType, provider.DisplayName, provider.IsEnabled);
    }
}
