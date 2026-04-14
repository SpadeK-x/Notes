namespace LanScreenShare.Core;

public static class RoleDisplay
{
    public static string ToDisplayName(AppRole role) =>
        role switch
        {
            AppRole.A => "Role A",
            AppRole.B => "Role B",
            _ => "Not Selected",
        };
}
