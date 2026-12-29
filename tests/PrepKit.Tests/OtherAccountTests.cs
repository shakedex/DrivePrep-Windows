using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Windows.Win32;
using Windows.Win32.Security;

namespace PrepKit.Tests;

/// <summary>When the permission prompt is answered with another account's password, helper and window belong to different users.</summary>
public class OtherAccountTests
{
    /// <summary>Who may do what with a program, or with its proof of who runs it.</summary>
    sealed class Rights : NativeObjectSecurity
    {
        readonly System.Runtime.InteropServices.SafeHandle of;
        public Rights(System.Runtime.InteropServices.SafeHandle of) : base(false, ResourceType.KernelObject, of, AccessControlSections.Access | AccessControlSections.Owner) => this.of = of;

        /// <summary>As Windows sets it for a standard user's process, except that the owner has to be this account.</summary>
        public void OnlyForWindows(SecurityIdentifier? owner)
        {
            SetSecurityDescriptorSddlForm("D:P(A;;GA;;;SY)", AccessControlSections.Access);
            if (owner is not null) SetOwner(owner);
            Persist(of, owner is null ? AccessControlSections.Access : AccessControlSections.Access | AccessControlSections.Owner);
        }
        public override Type AccessRightType => typeof(int);
        public override Type AccessRuleType => typeof(AccessRule);
        public override Type AuditRuleType => typeof(AuditRule);
        public override AccessRule AccessRuleFactory(IdentityReference identity, int mask, bool inherited, InheritanceFlags inheritance, PropagationFlags propagation, AccessControlType type) => throw new NotSupportedException();
        public override AuditRule AuditRuleFactory(IdentityReference identity, int mask, bool inherited, InheritanceFlags inheritance, PropagationFlags propagation, AuditFlags flags) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // not even its proof of who runs it can be opened
    public void AnAdministratorCanSeeWhoseProgramItIs(bool closedToken)
    {
        using var me = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator), "Needs administrator rights");
        var own = Assert.IsType<SecurityIdentifier>(me.User);
        using var theirs = Process.Start(new ProcessStartInfo("cmd.exe", "/k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
        Assert.NotNull(theirs);
        var had = OthersPrograms.Allow(false);
        try
        {
            if (closedToken)
            {
                const TOKEN_ACCESS_MASK change = (TOKEN_ACCESS_MASK)0x60000;   // read and change who may open it
                Assert.True(PInvoke.OpenProcessToken(theirs.SafeHandle, change, out var token));
                using (token) new Rights(token).OnlyForWindows(null);
            }
            new Rights(theirs.SafeHandle).OnlyForWindows(own);
            Assert.Throws<Win32Exception>(() => new RunningProgram(theirs.Id));
            Assert.NotNull(OthersPrograms.Allow(true));
            using var seen = new RunningProgram(theirs.Id);
            Assert.Equal(own.Value, seen.User);
            Assert.EndsWith("cmd.exe", seen.File, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            OthersPrograms.Allow(had ?? false);
            theirs.Kill();
        }
    }

    [Fact]
    public void AnyAccountCanHoldTheMarkThatTheAppIsRunning()
    {
        var name = $@"Local\DrivePrep.Test.{Guid.NewGuid():N}";
        using var first = InUse.Make(name);
        Assert.NotNull(first);
        var rules = first.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<MutexAccessRule>();
        Assert.Contains(rules, r => r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null)) && r.MutexRights.HasFlag(MutexRights.Synchronize));
    }

    [Fact]
    public void AMarkMadeByAnotherAccountIsHeldToo()
    {
        var name = $@"Local\DrivePrep.Test.{Guid.NewGuid():N}";
        var access = new MutexSecurity();
        access.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), MutexRights.Synchronize, AccessControlType.Allow));
        using var theirs = MutexAcl.Create(false, name, out _, access);
        using var ours = InUse.Make(name);
        Assert.NotNull(ours);
    }
}
