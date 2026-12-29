// Elevated helper. Started by the window for one action; exits when it is done.
using PrepKit;

#if DEBUG
TestMachine.Require();
#endif
InUse.Tell();
var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "";
var folder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
bool IsWindow(string file) => file.Equals(Path.Combine(folder, "DrivePrep.exe"), StringComparison.OrdinalIgnoreCase);
return await HelperHost.Run(args, IsWindow, version);
