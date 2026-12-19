namespace ReTasked.Notifications;

public interface INotifier
{
    void Notify(string messageKey);
}

/// <summary>Keep a readable copy even if Windows suppresses the balloon. Games use a click-through overlay.</summary>
public sealed class NotificationRouter(Func<bool> inGame, Func<string, bool> balloon, Action<string> overlay,
    Action<string> panel) : INotifier
{
    public void Notify(string messageKey)
    {
        panel(messageKey);
        if (inGame() || !balloon(messageKey))
        {
            overlay(messageKey);
        }
    }
}
