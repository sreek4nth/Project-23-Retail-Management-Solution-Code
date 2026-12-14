using BoutiquePOS.Application.Common;
using BoutiquePOS.Domain.Enums;
using MediatR;

namespace BoutiquePOS.Application.Features.GstConfig.Setup;

public class SetupGstConfig_Command : IRequest<Result<SetupGstConfig_Response>>
{
    public string  GstRegistrationNumber { get; set; } = string.Empty;
    public string  LegalBusinessName     { get; set; } = string.Empty;
    public bool    IsInterStateEnabled   { get; set; }
    public GstType DefaultGstType        { get; set; } = GstType.Intrastate;
}

public class SetupGstConfig_Response
{
    public Guid     Id                    { get; set; }
    public string   GstRegistrationNumber { get; set; } = string.Empty;
    public string   LegalBusinessName     { get; set; } = string.Empty;
    public bool     IsInterStateEnabled   { get; set; }
    public GstType  DefaultGstType        { get; set; }
    public bool     IsActive              { get; set; }
    public DateTime CreatedAt             { get; set; }
    public DateTime UpdatedAt             { get; set; }
}