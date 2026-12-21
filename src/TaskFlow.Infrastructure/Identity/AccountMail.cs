using System.Net;
using System.Net.Mail;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TaskFlow.Infrastructure.Identity;

internal sealed class ResetOptions : DataProtectionTokenProviderOptions
{
    public ResetOptions()
    {
        Name = "TaskFlow.PasswordReset";
        TokenLifespan = TimeSpan.FromHours(1);
    }
}

internal sealed class ResetProvider(IDataProtectionProvider protection, IOptions<ResetOptions> options,
    ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
    : DataProtectorTokenProvider<ApplicationUser>(protection, options, logger);

public interface IAccountMail
{
    Task SendAsync(string email, bool reset, string token, CancellationToken cancellationToken);
}

internal sealed class AccountMail(IConfiguration configuration, ILogger<AccountMail> logger) : IAccountMail
{
    public async Task SendAsync(string email, bool reset, string token, CancellationToken cancellationToken)
    {
        var smtp = configuration.GetSection("Smtp");
        try
        {
            using var client = new SmtpClient(smtp["Host"], smtp.GetValue("Port", 587))
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(smtp["Username"], smtp["Password"]),
            };
            var action = reset ? "reset-password" : "confirm-email";
            using var message = new MailMessage(smtp["From"]!, email, $"TaskFlow: {action}",
                $"Use this token for {action} in TaskFlow:\n{token}");
            await client.SendMailAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or ArgumentException or FormatException)
        {
            logger.LogError("Account email delivery failed. Check SMTP settings and retry through the public request endpoint.");
        }
    }
}
