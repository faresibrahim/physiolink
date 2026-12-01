using FirebaseAdmin.Messaging;
using Microsoft.Extensions.Logging;

public class FirebasePushNotificationSender : IPushNotificationSender
{
    // Enough to tell devices apart in logs without writing the whole token out.
    private static string TokenTail(string token) => token.Length <= 8 ? token : token[^8..];

    private readonly ILogger<FirebasePushNotificationSender> _logger;

    public FirebasePushNotificationSender(ILogger<FirebasePushNotificationSender> logger)
    {
        _logger = logger;
    }

    public async Task SendAsync(
        string deviceToken,
        string title,
        string body,
        IDictionary<string, string> data,
        CancellationToken cancellationToken = default)
    {
        var message = new Message
        {
            Token = deviceToken,
            Notification = new FirebaseAdmin.Messaging.Notification { Title = title, Body = body },
            Data = new Dictionary<string, string>(data),
            Android = new AndroidConfig
            {
                // Delivery priority (wakes the device promptly) — separate from the
                // channel below, which controls visual importance/banner behavior.
                Priority = Priority.High,
                Notification = new AndroidNotification
                {
                    // Must match the channel id NotificationService.initialize() creates
                    // on the Flutter side, or Android silently falls back to its default
                    // (low-importance, no heads-up banner) channel.
                    ChannelId = "physiolink_default",
                },
            },
        };

        // DefaultInstance is null when the API started without Firebase credentials
        // (FIREBASE_SERVICE_ACCOUNT_JSON_B64 unset) — say so instead of a bare NRE.
        var messaging = FirebaseMessaging.DefaultInstance;
        if (messaging is null)
        {
            _logger.LogError("Push not sent: Firebase is not configured (FIREBASE_SERVICE_ACCOUNT_JSON_B64 unset). Title: {Title}", title);
            throw new InvalidOperationException("Firebase is not configured.");
        }

        try
        {
            var messageId = await messaging.SendAsync(message, cancellationToken);
            _logger.LogInformation("Push sent: {Title} (token ...{TokenTail}, firebase id {MessageId})",
                title, TokenTail(deviceToken), messageId);
        }
        catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
        {
            // service layer can null out Patient.DeviceToken instead of retrying forever.
            _logger.LogWarning("Push not delivered: token ...{TokenTail} is unregistered (app removed or token rotated); caller should clear it",
                TokenTail(deviceToken));
            throw;
        }
        catch (FirebaseMessagingException ex)
        {
            // e.g. ThirdPartyAuthError = Firebase has no valid APNs key for iOS.
            _logger.LogError(ex, "Push rejected by Firebase: {ErrorCode} / {FirebaseError} (token ...{TokenTail})",
                ex.MessagingErrorCode, ex.ErrorCode, TokenTail(deviceToken));
            throw;
        }
    }
}