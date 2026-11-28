using BudgetTracker.Core.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BudgetTracker.Infrastructure.Services;

public class EmailService(IHttpClientFactory httpClientFactory, IConfiguration configuration) : IEmailService
{
    // Brevo:Url existe para o ambiente e2e apontar para um servidor falso; produção usa o padrão.
    private const string DefaultBrevoApiUrl = "https://api.brevo.com/v3/smtp/email";

    private async Task SendAsync(string toEmail, string subject, string htmlBody)
    {
        var payload = new
        {
            sender = new
            {
                name = configuration["EmailSender:SenderName"] ?? "Expense Tracker",
                email = configuration["EmailSender:From"]
            },
            to = new[] { new { email = toEmail } },
            subject,
            htmlContent = htmlBody
        };

        var client = httpClientFactory.CreateClient("Brevo");
        var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        var response = await client.PostAsync(configuration["Brevo:Url"] ?? DefaultBrevoApiUrl, content);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"Brevo error {(int)response.StatusCode}: {error}");
        }
    }

    public async Task SendAccountDeletionCodeAsync(string email, string code)
    {
        var htmlBody = $@"
        <!DOCTYPE html>
        <html lang='pt-BR'>
        <head><meta charset='UTF-8' /></head>
        <body style='font-family: Arial, sans-serif; background-color:#f4f4f4; padding:40px;'>
            <table width='600' style='background:#fff; border-radius:8px; margin:auto;'>
                <tr>
                    <td style='padding:32px;'>
                        <h2 style='color:#111827;'>Excluir sua conta</h2>
                        <p style='color:#6B7280; font-size:16px; line-height:1.6;'>
                            Recebemos um pedido para excluir sua conta e todos os seus dados.
                            Use o código abaixo para confirmar. Ele vale por 15 minutos.
                        </p>
                        <div style='font-size:28px; font-weight:bold; letter-spacing:4px; color:#DC2626; margin:24px 0;'>{code}</div>
                        <p style='color:#6B7280; font-size:14px;'>Se não foi você, ignore este e-mail: nada será apagado.</p>
                    </td>
                </tr>
            </table>
        </body>
        </html>";

        await SendAsync(email, "Código para excluir sua conta", htmlBody);
    }

    public async Task SendCodeToEmailAsync(string email, string id, string token)
    {
        var url = $"{configuration["FrontEndUrl"]}/verify-email/{id}";
        var htmlBody = $@"
            <!DOCTYPE html>
            <html lang='en'>
            <head><meta charset='UTF-8' /></head>
            <body style='font-family: Arial, sans-serif; background-color:#f4f4f4; padding: 40px;'>
                <table width='600' style='background:#fff; border-radius:8px; padding:32px; margin:auto;'>
                    <tr>
                        <td style='background:#4F46E5; padding:24px; text-align:center;'>
                            <h1 style='color:#fff; margin:0;'>Controle Financeiro</h1>
                        </td>
                    </tr>
                    <tr>
                        <td style='padding:32px;'>
                            <h2 style='color:#111827;'>Confirme sua conta</h2>
                            <p style='color:#6B7280; font-size:16px; line-height:1.6;'>
                                Obrigado por se cadastrar! Use o código abaixo ou clique no botão para verificar seu email.
                            </p>

                            <p style='color:#111827; font-size:14px; text-align:center; margin:32px 0 8px 0;'>Seu código de verificação:</p>
                            <div style='text-align:center; font-size:32px; font-weight:bold; letter-spacing:8px; color:#4F46E5; background:#EEF2FF; border-radius:8px; padding:16px; margin:0 auto 8px auto; max-width:280px;'>
                                {token}
                            </div>

                            <div style='text-align:center; margin:32px 0;'>
                                <a href='{url}'
                                   style='background:#4F46E5; color:#fff; padding:14px 32px;
                                          border-radius:6px; font-size:16px; text-decoration:none;'>
                                    Verificar minha conta
                                </a>
                            </div>
                            <p style='color:#9CA3AF; font-size:13px;'>
                                Se não criou uma conta, ignore este email.
                            </p>
                        </td>
                    </tr>
                </table>
            </body>
            </html>";

        await SendAsync(email, "Account Confirmation", htmlBody);
    }

    public async Task SendVerificationEmailAsync(string email, string token)
    {
        var url = $"{configuration["FrontEndUrl"]}/reset-code?email={Uri.EscapeDataString(email)}";
        var htmlBody = $@"
        <!DOCTYPE html>
        <html lang='en'>
        <head><meta charset='UTF-8' /></head>
        <body style='font-family: Arial, sans-serif; background-color:#f4f4f4; padding: 40px;'>
            <table width='600' style='background:#fff; border-radius:8px; padding:32px; margin:auto;'>
                <tr>
                    <td style='background:#4F46E5; padding:24px; text-align:center;'>
                        <h1 style='color:#fff; margin:0;'>Expense Tracker</h1>
                    </td>
                </tr>
                <tr>
                    <td style='padding:32px;'>
                        <h2 style='color:#111827;'>Redefinir senha</h2>
                        <p style='color:#6B7280; font-size:16px; line-height:1.6;'>
                            Clique no botão abaixo para redefinir sua senha.
                        </p>

                        <p style='color:#111827; font-size:14px; margin:24px 0 8px 0;'>Seu código de verificação:</p>
                        <div style='font-size:28px; font-weight:bold; letter-spacing:4px; color:#4F46E5; margin-bottom:24px;'>
                            {token}
                        </div>

                        <div style='text-align:center; margin:32px 0;'>
                            <a href='{url}'
                               style='background:#4F46E5; color:#fff; padding:14px 32px;
                                      border-radius:6px; font-size:16px; text-decoration:none;'>
                                Redefinir minha senha
                            </a>
                        </div>
                    </td>
                </tr>
            </table>
        </body>
        </html>";

        await SendAsync(email, "Reset password", htmlBody);
    }
}

