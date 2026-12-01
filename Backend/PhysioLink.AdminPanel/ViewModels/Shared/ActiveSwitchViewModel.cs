namespace PhysioLink.AdminPanel.ViewModels.Shared;

public class ActiveSwitchViewModel
{
    // MVC controller whose SetActive action handles the switch.
    public required string Controller { get; set; }
    public required Guid Id { get; set; }
    // Whose switch this is, for screen readers.
    public required string Name { get; set; }
    public required bool IsActive { get; set; }
}
