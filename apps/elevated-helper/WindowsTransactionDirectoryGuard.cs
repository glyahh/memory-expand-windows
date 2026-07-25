using System.Security.AccessControl;
using System.Security.Principal;

namespace MemoryExpand.ElevatedHelper;

public interface ITransactionDirectoryGuard
{
    void EnsureSafe(string root, string transactionDirectory);
}

public sealed class WindowsTransactionDirectoryGuard : ITransactionDirectoryGuard
{
    private static readonly HashSet<string> BroadWriteSids = new(StringComparer.Ordinal)
    {
        "S-1-1-0",      // Everyone
        "S-1-5-11",     // Authenticated Users
        "S-1-5-32-545"  // BUILTIN\\Users
    };

    private const FileSystemRights DangerousWriteRights =
        FileSystemRights.WriteData |
        FileSystemRights.AppendData |
        FileSystemRights.CreateDirectories |
        FileSystemRights.CreateFiles |
        FileSystemRights.Delete |
        FileSystemRights.ChangePermissions |
        FileSystemRights.TakeOwnership |
        FileSystemRights.FullControl;

    public void EnsureSafe(string root, string transactionDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The elevated helper is supported only on Windows.");
        }

        var rootDirectory = new DirectoryInfo(root);
        var transactionsDirectory = new DirectoryInfo(Path.Combine(root, "transactions"));
        var transaction = new DirectoryInfo(transactionDirectory);
        if (!rootDirectory.Exists || !transactionsDirectory.Exists || !transaction.Exists)
        {
            throw new InvalidOperationException("Transaction storage directory does not exist.");
        }

        EnsureNotReparsePoint(rootDirectory);
        EnsureNotReparsePoint(transactionsDirectory);
        EnsureNotReparsePoint(transaction);

        using var currentIdentity = WindowsIdentity.GetCurrent();
        var currentUser = currentIdentity.User
            ?? throw new InvalidOperationException("The current Windows user SID is unavailable.");
        EnsureOwnedByCurrentUser(rootDirectory, currentUser);
        EnsureOwnedByCurrentUser(transactionsDirectory, currentUser);
        EnsureOwnedByCurrentUser(transaction, currentUser);
    }

    private static void EnsureOwnedByCurrentUser(DirectoryInfo directory, SecurityIdentifier currentUser)
    {
        var security = directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner is null || !owner.Equals(currentUser))
        {
            throw new InvalidOperationException("Transaction directory owner does not match the requesting user.");
        }

        foreach (var rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                     .OfType<FileSystemAccessRule>())
        {
            if (rule.AccessControlType == AccessControlType.Allow &&
                rule.IdentityReference is SecurityIdentifier sid &&
                BroadWriteSids.Contains(sid.Value) &&
                (rule.FileSystemRights & DangerousWriteRights) != 0)
            {
                throw new InvalidOperationException("Transaction directory is writable by a broad Windows principal.");
            }
        }
    }

    private static void EnsureNotReparsePoint(FileSystemInfo info)
    {
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Reparse points are not allowed in transaction storage.");
        }
    }
}
