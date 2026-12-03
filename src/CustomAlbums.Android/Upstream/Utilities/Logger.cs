using MelonLoader;

namespace CustomAlbums.Utilities;

public sealed class Logger
{
    private readonly MelonLogger.Instance logger;
    public Logger(string scope) => logger = new MelonLogger.Instance("CA." + scope);
    public void Msg(string message) => logger.Msg(message);

    public void Warning(string message) => logger.Warning(message);
}
