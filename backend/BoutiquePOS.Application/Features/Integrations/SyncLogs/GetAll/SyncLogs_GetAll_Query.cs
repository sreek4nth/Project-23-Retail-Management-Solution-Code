using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.Integrations.SyncLogs.GetAll;

public record SyncLogs_GetAll_Query(Guid? IntegrationProviderId, SyncType? SyncType, SyncStatus? Status) : IRequest<List<SyncLogs_GetAll_Response>>;
