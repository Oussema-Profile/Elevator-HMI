using System.IO;
using System.Net.Sockets;
using System.Text;

namespace ElevatorHmi;

public sealed class ElevatorClient : IDisposable
{
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly int _timeoutMilliseconds;
    private string _host;
    private int _port;
    private bool _disposed;

    public ElevatorClient(string host, int port, int timeoutMilliseconds = 3000)
    {
        _host = host;
        _port = port;
        _timeoutMilliseconds = timeoutMilliseconds;
    }

    public void UpdateEndpoint(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port));

        _host = host.Trim();
        _port = port;
    }

    public Task<string> PingAsync(CancellationToken cancellationToken = default) => SendCommandAsync("PING", cancellationToken);
    public Task<string> GoToFloorAsync(int floor, CancellationToken cancellationToken = default)
    {
        if (floor is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(floor));
        return SendCommandAsync("FLOOR" + floor, cancellationToken);
    }

    public Task<string> StopAsync(CancellationToken cancellationToken = default) => SendCommandAsync("STOP", cancellationToken);
    public Task<string> PowerAsync(CancellationToken cancellationToken = default) => SendCommandAsync("POWER", cancellationToken);
    public Task<string> ResetAsync(CancellationToken cancellationToken = default) => SendCommandAsync("RESET", cancellationToken);
    public Task<string> StatusAsync(CancellationToken cancellationToken = default) => SendCommandAsync("STATUS", cancellationToken);

    public async Task<string> SendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _commandLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeoutMilliseconds);
            using var client = new TcpClient();
            await client.ConnectAsync(_host, _port, timeout.Token).ConfigureAwait(false);

            await using NetworkStream stream = client.GetStream();
            byte[] request = Encoding.ASCII.GetBytes(command + "\r\n");
            await stream.WriteAsync(request, timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);

            using var reader = new StreamReader(stream, Encoding.ASCII, false, 256, leaveOpen: true);
            string? reply = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if (reply is null)
                throw new IOException("Le serveur a fermé la connexion sans réponse.");
            return reply.TrimEnd('\r');
        }
        finally
        {
            _commandLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _commandLock.Dispose();
    }
}

public sealed record ElevatorStatus(
    string Etat,
    int Position,
    int Destination,
    int Sens,
    bool Moteur,
    bool PorteOuverte,
    bool Alarme,
    bool BatterieSecours);
