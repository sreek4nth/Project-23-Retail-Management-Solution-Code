using BoutiquePOS.Domain.Common;

namespace BoutiquePOS.Domain.Entities.Admin;

/// <summary>
/// W5.1-2a (W5.1-02; HW-02, HW-03, HW-07, HW-08; Set 02 09 "Device profile and qualification"): one scanner or printer
/// set up for a counter, a shop or the whole business. Records the model, connection, driver notes, browser/OS and
/// paper layout, the scanner's input behaviour (prefix, suffix, end key, repeat-read window), a version that goes up
/// with every change, and the last test result as reported by the person who tested it. A profile is not proof that
/// the device works: physical qualification needs the actual device.
/// </summary>
public class DeviceProfile : TenantAwareEntity
{
    public string Kind { get; set; } = string.Empty;           // Scanner | Printer
    public string Alias { get; set; } = string.Empty;          // e.g. "Counter 1 scanner"
    public string Model { get; set; } = string.Empty;          // as written on the device
    public string Connection { get; set; } = string.Empty;     // e.g. "USB keyboard mode", "USB", "Serial", "Network"
    public string? DriverNotes { get; set; }
    public string? BrowserOs { get; set; }
    public Guid? ShopId { get; set; }                          // null = whole business
    public Guid? CounterId { get; set; }                       // null = every counter of the shop
    // Scanner input behaviour (ignored for a printer). Defaults keep today's behaviour.
    public string? ScannerPrefix { get; set; }
    public string? ScannerSuffix { get; set; }
    public string? ScannerTerminator { get; set; }             // Enter | Tab (null = Enter)
    public int DuplicateWindowMs { get; set; }                 // 0 = no repeat read is dropped
    // Printer (ignored for a scanner).
    public string? PaperLayout { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTime? LastTestAt { get; set; }
    public string? LastTestOutcome { get; set; }               // Passed | Failed
    public string? LastTestNote { get; set; }
    public Guid? LastTestByUserId { get; set; }
    public Guid UpdatedByUserId { get; set; }
}
