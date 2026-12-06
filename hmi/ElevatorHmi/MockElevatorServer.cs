using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ElevatorHmi.Models;

namespace ElevatorHmi;

public sealed class MockElevatorServer : IAsyncDisposable
{
    public const int DefaultPort = 5001;

    private readonly TcpListener _listener;
    private ElevatorEngine _engine = new();
    private readonly object _stateLock = new();
    private CancellationTokenSource? _stop;
    private Task? _acceptLoop;
    private bool _powerLoss;

    public MockElevatorServer(int port = DefaultPort)
    {
        Port = port;
        _listener = new TcpListener(IPAddress.Loopback, port);
    }

    public int Port { get; }

    public Task StartAsync()
    {
        if (_stop is not null)
            return Task.CompletedTask;

        _stop = new CancellationTokenSource();
        _listener.Start();
        _acceptLoop = AcceptLoopAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop is null)
            return;

        _stop.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        _stop.Dispose();
        _stop = null;
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            _ = HandleClientAsync(client, cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                await using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 256, leaveOpen: true);
                string? command = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (command is null)
                    return;

                string reply = Process(command.Trim());
                byte[] response = Encoding.ASCII.GetBytes(reply + "\r\n");
                await stream.WriteAsync(response, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (IOException)
            {
            }
        }
    }

    private string Process(string command)
    {
        lock (_stateLock)
        {
            long now = Environment.TickCount64;
            switch (command)
            {
                case "PING":
                    return "PONG";
                case "FLOOR0":
                case "FLOOR1":
                case "FLOOR2":
                    _engine.Tick(new ElevatorInputs(command == "FLOOR0", command == "FLOOR1", command == "FLOOR2", false, _powerLoss), now);
                    return "ACK|FLOOR";
                case "STOP":
                    _engine.Tick(new ElevatorInputs(false, false, false, true, _powerLoss), now);
                    return "ACK|STOP";
                case "POWER":
                    _powerLoss = true;
                    _engine.Tick(new ElevatorInputs(false, false, false, false, true), now);
                    return "ACK|POWER";
                case "RESET":
                    _powerLoss = false;
                    _engine = new ElevatorEngine();
                    return "ACK|RESET";
                case "STATUS":
                    ElevatorData data = _engine.Tick(new ElevatorInputs(false, false, false, false, _powerLoss), now);
                    return $"STATE|{data.State.ToString().ToUpperInvariant()}|{data.Position}|{data.Destination}|{data.Direction}|{(data.Motor ? 1 : 0)}|{(data.DoorOpen ? 1 : 0)}|{(data.Alarm ? 1 : 0)}|{(data.Battery ? 1 : 0)}";
                default:
                    return "ERROR|INVALID_COMMAND";
            }
        }
    }
}
