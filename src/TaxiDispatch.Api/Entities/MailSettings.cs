namespace TaxiDispatch.Api.Entities;

/// <summary>How the connection to the mail server is secured.</summary>
public enum MailSecurity
{
    /// <summary>TLS when the server offers it.</summary>
    Auto,
    None,
    StartTls,
    SslOnConnect,
}

/// <summary>
/// The mail server (SMTP) for the ride-end emails (one row, id 1), edited in admin System settings → Email server.
/// Empty host = the server's own configuration (Smtp:* / docker-compose SMTP_*; Mailpit in Docker) is used.
/// The password is stored encrypted (ASP.NET Data Protection, keys in data_protection_keys) and never sent out.
/// </summary>
public class MailSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public MailSecurity Security { get; set; } = MailSecurity.Auto;
    public string? UserName { get; set; }

    /// <summary>Encrypted (Services/Mail/MailSettingsStore); NULL = none.</summary>
    public string? Password { get; set; }

    /// <summary>Sender address, e.g. noreply@taxi.si.</summary>
    public string? FromAddress { get; set; }
}
