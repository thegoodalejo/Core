using System.Diagnostics;

namespace LeyendsServer;

/// <summary>Arranca el proceso de UnityGameServer que atiende una sala.</summary>
public interface IGameServerLauncher
{
    /// <summary>true si nadie lanza el proceso y hay que esperar a que se conecte uno abierto a mano.</summary>
    bool Manual { get; }

    IGameServerProcess Launch(int roomPort, int maxPlayers);
}

/// <summary>Liberarlo termina el proceso.</summary>
public interface IGameServerProcess : IDisposable
{
    bool HasExited { get; }
}

public sealed class ManualGameServerLauncher : IGameServerLauncher
{
    public bool Manual => true;
    public IGameServerProcess Launch(int roomPort, int maxPlayers) => throw new NotSupportedException();
}

public sealed class ProcessGameServerLauncher(string executablePath) : IGameServerLauncher
{
    public bool Manual => false;

    public IGameServerProcess Launch(int roomPort, int maxPlayers)
    {
        var start = new ProcessStartInfo(executablePath) { UseShellExecute = false };
        foreach (string arg in new[] { "-port", $"{roomPort}", "-maxPlayers", $"{maxPlayers}", "-batchmode", "-nographics" })
            start.ArgumentList.Add(arg);
        return new Running(Process.Start(start) ?? throw new InvalidOperationException("El proceso no arrancó"));
    }

    private sealed class Running(Process process) : IGameServerProcess
    {
        public bool HasExited => process.HasExited;

        public void Dispose()
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Log.Error("No se pudo cerrar un servidor de partida", ex);
            }
            process.Dispose();
        }
    }
}
