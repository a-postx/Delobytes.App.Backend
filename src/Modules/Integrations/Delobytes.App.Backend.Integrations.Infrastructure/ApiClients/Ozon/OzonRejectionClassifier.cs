using Delobytes.App.Backend.Integrations.Application.SalesChannels;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

/// <summary>
/// Classifies an Ozon rejection. Ozon answers <c>403</c> for several unrelated causes and reports the
/// real one in the body, so status alone cannot decide whether the connection must stop.
/// </summary>
internal static class OzonRejectionClassifier
{
    // Domain code Ozon returns for an expired key: {"code":7,"message":"Api-key has expired..."}.
    private const int ExpiredKeyCode = 7;

    // Domain code for a Client-Id/Api-Key pair Ozon does not accept.
    private const int InvalidCredentialsCode = 16;

    /// <summary>
    /// Classifies a non-success response, or returns null when it is not a credential rejection.
    /// </summary>
    /// <param name="statusCode">HTTP status code.</param>
    /// <param name="errorCode">Ozon domain code, when reported.</param>
    /// <param name="errorMessage">Ozon message, when reported.</param>
    /// <returns>The rejection kind, or null.</returns>
    public static ChannelAuthorizationFailure? Classify(int statusCode, int? errorCode, string? errorMessage)
    {
        if (statusCode is not (401 or 403 or 404))
        {
            return null;
        }

        string? message = errorMessage;

        if (errorCode == ExpiredKeyCode || Contains(message, "has expired"))
        {
            return ChannelAuthorizationFailure.Expired;
        }

        if (errorCode == InvalidCredentialsCode
            || Contains(message, "deactivated")
            || Contains(message, "invalid api-key")
            || Contains(message, "invalid api key"))
        {
            return ChannelAuthorizationFailure.Invalid;
        }

        if (Contains(message, "required role") || Contains(message, "role for a method"))
        {
            return ChannelAuthorizationFailure.RoleMissing;
        }

        if (Contains(message, "restricted to specific ip"))
        {
            return ChannelAuthorizationFailure.IpRestricted;
        }

        return null;
    }

    /// <summary>
    /// Builds the explanation the run and the alert show to the user. Deliberately silent about
    /// whether the connection was stopped: an expired-key answer fails the run first and only a
    /// repeated one stops the connection, and the message travels to both.
    /// </summary>
    /// <param name="failure">Rejection kind.</param>
    /// <param name="providerMessage">Verbatim Ozon message, when reported.</param>
    /// <returns>Human-readable explanation.</returns>
    public static string BuildMessage(ChannelAuthorizationFailure failure, string? providerMessage)
    {
        string explanation = failure switch
        {
            ChannelAuthorizationFailure.Expired =>
                "Ozon отклонил API-ключ: срок действия истёк. Выпустите новый ключ в кабинете Ozon и обновите подключение.",
            ChannelAuthorizationFailure.Invalid =>
                "Ozon отклонил API-ключ: ключ недействителен (отозван или не совпадает с Client-Id). Выпустите новый ключ и обновите подключение.",
            ChannelAuthorizationFailure.RoleMissing =>
                "Ozon отклонил запрос: у API-ключа нет прав (роли) на этот метод.",
            ChannelAuthorizationFailure.IpRestricted =>
                "Ozon отклонил запрос: API-ключ ограничен другим IP-адресом.",
            _ =>
                "Ozon отклонил запрос авторизации.",
        };

        return string.IsNullOrWhiteSpace(providerMessage)
            ? explanation
            : $"{explanation} Ответ Ozon: {providerMessage}";
    }

    private static bool Contains(string? value, string fragment)
    {
        return value?.Contains(fragment, StringComparison.OrdinalIgnoreCase) == true;
    }
}
