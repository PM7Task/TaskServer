using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace SmartHire.Infrastructure.Communications;

internal sealed class ApplicationEmailSender
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string? localDirectory;
    private readonly MailAddress? from;
    private readonly string? host;
    private readonly int port;
    private readonly NetworkCredential? credentials;

    public ApplicationEmailSender(IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection("ApplicationEmail");
        if (section["Mode"] == "local" && (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
            && section["Directory"] is { } directory && Path.IsPathFullyQualified(directory))
        {
            localDirectory = directory;
        }

        if (section["Mode"] != "smtp" || string.IsNullOrWhiteSpace(section["Smtp:Host"])
            || !TryParse(section["Smtp:From"], out var sender)
            || (section["Smtp:Port"] is { } value && (!int.TryParse(value, out port) || port is < 1 or > 65535)))
        {
            return;
        }

        var user = section["Smtp:Username"];
        var password = section["Smtp:Password"];
        if (string.IsNullOrWhiteSpace(user) != string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        from = sender;
        host = section["Smtp:Host"];
        port = port == 0 ? 587 : port;
        credentials = string.IsNullOrWhiteSpace(user) ? null : new NetworkCredential(user, password);
    }

    public bool IsAvailable => localDirectory is not null || host is not null;

    public static bool TryParse(string? email, [NotNullWhen(true)] out MailAddress? address) =>
        MailAddress.TryCreate(email, out address) && address.Address.Equals(email?.Trim(), StringComparison.OrdinalIgnoreCase);

    public async Task SendAsync(Guid id, MailAddress recipient, string subject, string body, CancellationToken cancellationToken)
    {
        if (localDirectory is not null)
        {
            await SaveLocalAsync(id, recipient, subject, body, cancellationToken);
            return;
        }

        using var client = new SmtpClient(host!, port)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = credentials
        };
        using var mail = new MailMessage(from!, recipient) { Subject = subject, Body = body, IsBodyHtml = false };
        mail.Headers.Add("Message-ID", $"<{id:N}@{from!.Host}>");
        await client.SendMailAsync(mail, cancellationToken);
    }

    private async Task SaveLocalAsync(Guid id, MailAddress recipient, string subject, string body, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(localDirectory!);
        var path = Path.Combine(localDirectory!, $"{id:N}.json");
        if (File.Exists(path))
        {
            return;
        }

        var temporary = Path.Combine(localDirectory!, $"{id:N}-{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var stream = new FileStream(temporary, options))
            {
                await JsonSerializer.SerializeAsync(stream, new { id, recipient = recipient.Address, subject, body }, Json, cancellationToken);
            }

            try
            {
                File.Move(temporary, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // The previous delivery finished before its database status was saved.
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
