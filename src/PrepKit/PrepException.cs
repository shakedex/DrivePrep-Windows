namespace PrepKit;

public enum PrepError
{
    DriveChanged, BadName, NotMounted, NoAccess, ReadOnly, NotEnoughSpace, MoreThanShown, InUse, Protected, ListUnreadable,
    CannotIdentify, NotFullyRead, NoFreeLetter, CannotFormat, Offline, Refused, NotFinished, Failed,
}

/// <param name="words">What the user reads, when it isn't the usual text of this error.</param>
/// <param name="log">The step that failed and all that Windows said about it.</param>
public sealed class PrepException(PrepError error, string? words = null, string log = "") : Exception(words ?? Words(error))
{
    public PrepError Error => error;
    public string Log => log;

    static string Words(PrepError error) => error switch
    {
        PrepError.DriveChanged => "Not the drive you selected",
        PrepError.BadName => "This name can’t be used",
        PrepError.NotMounted => "Not mounted",
        PrepError.NoAccess => "Windows is blocking access",
        PrepError.ReadOnly => "The drive is read-only",
        PrepError.NotEnoughSpace => "Not enough free space",
        PrepError.MoreThanShown => "New files on it",
        PrepError.InUse => "Still in use",
        PrepError.Protected => "This drive is protected",
        PrepError.ListUnreadable => "Can’t read the protected list",
        PrepError.CannotIdentify => "Format it first",   // that gives it the IDs a lock needs
        PrepError.NotFullyRead => "Part of it can’t be read",
        PrepError.NoFreeLetter => "No free drive letter",
        PrepError.CannotFormat => "Can’t format this kind of drive",
        PrepError.Offline => "Offline",
        PrepError.Refused => "Not allowed",
        PrepError.NotFinished => "Not finished",
        _ => "Something went wrong",
    };
}
