using System;
using System.Diagnostics;
using System.Security.Principal;

namespace IconGrid.Helpers.Hardware;

internal static class EtwAccessRequirements
{
    private const string DanishPerformanceLogUsersName = "Brugere af ydelseslog";
    private const string EnglishPerformanceLogUsersName = "Performance Log Users";

    /// <summary>
    /// Reads the ETW access requirements for the current user.
    /// </summary>
    /// <param name="etwVerified">
    /// Result of an actual ETW probe (or of the running elevated FPS agent). When it
    /// is true the pipeline has ETW access, so a missing group membership is not a
    /// blocker and must not be presented as one.
    /// </param>
    public static EtwAccessStatus GetCurrentStatus(bool? etwVerified = null)
    {
        var identity = WindowsIdentity.GetCurrent();
        var isElevated = IsCurrentProcessElevated(identity);

        var isMember = false;
        string groupDisplayName;

        try
        {
            var perfLogUsersSid = new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null);
            groupDisplayName = TryTranslateGroupName(perfLogUsersSid) ?? DanishPerformanceLogUsersName;
            isMember = identity.Groups?.Contains(perfLogUsersSid) == true;
        }
        catch
        {
            groupDisplayName = DanishPerformanceLogUsersName;
        }

        var userDisplay = identity.Name ?? $"{Environment.MachineName}\\{Environment.UserName}";

        // The ETW probe (or the running elevated FPS agent) is the authoritative
        // signal: when it succeeded, ETW access exists and a missing group
        // membership is not a blocker. Group membership is still tracked so the
        // admin fix stays available for the non-elevated fallback path.
        var etwReady = etwVerified == true;
        var isReady = etwReady || isMember;

        var summary = !isReady
            ? "Performance Log Users membership is missing and the ETW probe did not get access. Run the fix, then sign out/in (or use the elevated FPS agent)."
            : etwReady && !isMember
                ? "ETW FPS access works without Performance Log Users membership (the elevated FPS agent provides it). No sign-out needed."
                : isMember && !etwReady
                    ? "The user is a member of Performance Log Users, but the ETW probe did not get access. Try the FPS pipeline test."
                    : "FPS ETW setup looks ready for this user.";

        var guidance = isReady
            ? "FPS already has ETW access. The group membership is a fallback for non-elevated runs."
            : "Run the admin fix if FPS does not work. Membership only takes effect after a sign-out/in, so use the elevated FPS agent (the installer configures it) to avoid the sign-out.";

        var command = $"net localgroup \"{groupDisplayName}\" \"{userDisplay}\" /add";

        return new EtwAccessStatus(
            userDisplay,
            groupDisplayName,
            isElevated,
            isMember,
            isReady,
            summary,
            guidance,
            command);
    }

    public static bool TryLaunchElevatedSetup(string userDisplayName, string? groupDisplayName = null)
    {
        try
        {
            // Resolve the built-in group by its well-known SID instead of relying on a
            // localized display name. This avoids failures when the translated name
            // includes a scope such as "BUILTIN\Brugere af ydelseslog".
            //
            // The script is idempotent: "already a member" is a normal outcome, not an
            // error, and the user gets a truthful message instead of a red PowerShell
            // error for doing nothing wrong.
            var escapedUser = userDisplayName.Replace("'", "''");
            var script =
                "$g = Get-LocalGroup -SID 'S-1-5-32-559' -ErrorAction Stop; " +
                $"$u = '{escapedUser}'; " +
                "$m = @(Get-LocalGroupMember -Group $g -ErrorAction Stop); " +
                "$has = $false; " +
                "foreach ($x in $m) { if ($x.Name -eq $u) { $has = $true } }; " +
                "if (-not $has) { Add-LocalGroupMember -Group $g -Member $u -ErrorAction Stop; " +
                "Write-Host ('Added ' + $u + ' to ' + $g.Name + '.') } " +
                "else { Write-Host ($u + ' is already a member of ' + $g.Name + '.') }; " +
                "Write-Host 'IconGrid FPS setup finished. Sign out and back in only if FPS still shows --.'; " +
                "Start-Sleep -Seconds 3";

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -Command \"{script}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Normal
            };

            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCurrentProcessElevated(WindowsIdentity identity)
    {
        try
        {
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string? TryTranslateGroupName(SecurityIdentifier sid)
    {
        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch
        {
            return null;
        }
    }
}

internal sealed record EtwAccessStatus(
    string UserDisplayName,
    string GroupDisplayName,
    bool IsCurrentProcessElevated,
    bool IsUserInPerformanceLogUsers,
    bool IsReadyForEtwFps,
    string Summary,
    string Guidance,
    string SuggestedAddCommand);
