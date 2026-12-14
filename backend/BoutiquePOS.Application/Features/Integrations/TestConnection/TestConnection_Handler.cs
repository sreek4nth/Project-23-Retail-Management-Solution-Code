using BoutiquePOS.Application.Common.Exceptions;
using BoutiquePOS.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BoutiquePOS.Application.Features.Integrations.TestConnection;

public class TestConnection_Handler : IRequestHandler<TestConnection_Command, TestConnection_Response>
{
    private readonly IAppDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly ICredentialEncryptionService _encryption;
    private readonly IEnumerable<IEcommerceConnector> _connectors;

    public TestConnection_Handler(
        IAppDbContext context,
        ITenantContext tenantContext,
        ICredentialEncryptionService encryption,
        IEnumerable<IEcommerceConnector> connectors)
    {
        _context = context;
        _tenantContext = tenantContext;
        _encryption = encryption;
        _connectors = connectors;
    }

    public async Task<TestConnection_Response> Handle(TestConnection_Command request, CancellationToken cancellationToken)
    {
        var tenantId = _tenantContext.TenantId;

        var provider = await _context.IntegrationProviders
            .Include(p => p.Credentials)
            .FirstOrDefaultAsync(p => p.Id == request.IntegrationProviderId && p.TenantId == tenantId, cancellationToken);

        if (provider is null)
            throw new NotFoundException("Integration provider not found.");

        var connector = _connectors.FirstOrDefault(c => c.ProviderType == provider.ProviderType);
        if (connector is null)
        {
            throw new ValidationException(new[]
            {
                new ValidationFailure("ProviderType", $"No connector is registered for provider type '{provider.ProviderType}'.")
            });
        }

        var credentials = provider.Credentials.ToDictionary(c => c.CredentialKey, c => _encryption.Decrypt(c.EncryptedValue));

        var result = await connector.TestConnectionAsync(credentials, cancellationToken);

        provider.LastTestedAt = DateTime.UtcNow;
        provider.LastTestSucceeded = result.Success;
        await _context.SaveChangesAsync(cancellationToken);

        return new TestConnection_Response(result.Success, result.Message ?? string.Empty);
    }
}
