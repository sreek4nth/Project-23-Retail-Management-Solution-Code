namespace BoutiquePOS.Application.Common.Exceptions;

// New in Phase 10. The existing global exception handler (added in Phase 9 to map
// FluentValidation's ValidationException -> 400) only handles that one exception type.
// This adds a 404 case for "record not found" scenarios, which Phase 10's integration
// lookups (provider, mapping, sync log, order) need. See README "Program.cs" section
// for the one-line addition required to map this to a 404 response.
public class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}
