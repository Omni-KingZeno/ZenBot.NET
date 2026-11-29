namespace SysBot.Base;

public static class EchoUtil
{
    public static readonly List<Action<string>> Forwarders = [];
    private static readonly Lock ForwardersLock = new();

    public static void AddForwarder(Action<string> forwarder)
    {
        lock (ForwardersLock)
            Forwarders.Add(forwarder);
    }

    public static bool RemoveForwarder(Action<string> forwarder)
    {
        lock (ForwardersLock)
            return Forwarders.Remove(forwarder);
    }

    public static void Echo(string message)
    {
        Action<string>[] snapshot;
        lock (ForwardersLock)
            snapshot = [.. Forwarders];

        foreach (var fwd in snapshot)
        {
            try
            {
                fwd(message);
            }
            catch (Exception ex)
            {
                LogUtil.LogInfo($"Exception: {ex} occurred while trying to echo: {message} to the forwarder: {fwd}");
                LogUtil.LogSafe(ex);
            }
        }
        LogUtil.LogInfo(message);
    }
}
