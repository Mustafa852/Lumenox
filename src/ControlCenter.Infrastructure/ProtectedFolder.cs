using System.Security.AccessControl;
using System.Security.Principal;

namespace ControlCenter.Infrastructure;

/// <summary>
/// A folder everyone can read and only administrators can change. The elevated helper restores values
/// from a file in it, so an ordinary program must not be able to edit that file.
/// </summary>
public static class ProtectedFolder
{
    private const FileSystemRights ReadOnly = FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize;
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    // Without this entry the owner of a file may always change its permissions.
    private static readonly SecurityIdentifier OwnerRights = new("S-1-3-4");

    /// <summary>Needs administrator rights. Throws when the folder cannot be made trustworthy.</summary>
    public static void Prepare(string path)
    {
        // Anyone may create folders in ProgramData, so one that is already there proves nothing.
        if (Directory.Exists(path) && !IsTrusted(path))
        {
            Directory.Move(path, $"{path}.untrusted-{DateTime.UtcNow:yyyyMMddHHmmss}");
        }

        new DirectoryInfo(path).Create(Security());
        if (!IsTrusted(path))
        {
            throw new UnauthorizedAccessException($"The folder is not protected: {path}");
        }
    }

    public static bool IsTrusted(string path)
    {
        var folder = new DirectoryInfo(path);
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return false;
        }

        var security = folder.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        return security.AreAccessRulesProtected
            && IsAdministrative(security.GetOwner(typeof(SecurityIdentifier)))
            && security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().All(rule =>
                rule.AccessControlType == AccessControlType.Deny
                || IsAdministrative(rule.IdentityReference)
                || (rule.FileSystemRights & ~ReadOnly) == 0);
    }

    private static bool IsAdministrative(IdentityReference? identity) => Administrators.Equals(identity) || System.Equals(identity);

    private static DirectorySecurity Security()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(Administrators);
        foreach (var (identity, rights) in new[]
        {
            (Administrators, FileSystemRights.FullControl),
            (System, FileSystemRights.FullControl),
            (Users, FileSystemRights.ReadAndExecute),
            (OwnerRights, FileSystemRights.ReadAndExecute)
        })
        {
            security.AddAccessRule(new FileSystemAccessRule(identity, rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        return security;
    }
}
