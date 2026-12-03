using System.Text.Json;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

internal sealed class LocalAccountDelivery(IWebHostEnvironment environment, IConfiguration configuration) : IAccountDelivery
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string? directory = configuration["AuthDelivery:Directory"];

    public bool IsAvailable => (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        && !string.IsNullOrWhiteSpace(directory) && Path.IsPathFullyQualified(directory);

    public async Task DeliverAsync(AccountDelivery delivery, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("Account delivery is unavailable.");
        }

        Directory.CreateDirectory(directory!);
        var name = Guid.NewGuid().ToString("N");
        var draft = Path.Combine(directory!, name + ".tmp");
        var destination = Path.Combine(directory!, name + ".json");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var stream = new FileStream(draft, options))
            {
                await JsonSerializer.SerializeAsync(stream, delivery, Json, cancellationToken);
            }

            File.Move(draft, destination);
        }
        finally
        {
            File.Delete(draft);
        }
    }
}
