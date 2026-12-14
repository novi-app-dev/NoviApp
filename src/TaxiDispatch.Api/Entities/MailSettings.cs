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

/// <summary>How the mails go out: our own SMTP connection, or SendGrid's Web API (user's choice).</summary>
public enum MailProvider
{
    Smtp,
    Sendgrid,
}

/// <summary>
/// The mail server (SMTP) or SendGrid for the ride-end emails (one row, id 1), edited in admin System settings → Email server.
/// Empty host = the server's own configuration (Smtp:* / docker-compose SMTP_*; Mailpit in Docker) is used.
/// The password is stored encrypted (ASP.NET Data Protection, keys in data_protection_keys) and never sent out.
/// </summary>
public class MailSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Smtp = Host / Port / … below; Sendgrid = ApiKey + FromAddress.</summary>
    public MailProvider Provider { get; set; } = MailProvider.Smtp;

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public MailSecurity Security { get; set; } = MailSecurity.Auto;
    public string? UserName { get; set; }

    /// <summary>Encrypted (Services/Mail/MailSettingsStore); NULL = none.</summary>
    public string? Password { get; set; }

    /// <summary>SendGrid API key (permission Mail Send), encrypted like Password; NULL = none.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Sender address, e.g. noreply@taxi.si (with SendGrid: a verified sender).</summary>
    public string? FromAddress { get; set; }
}
