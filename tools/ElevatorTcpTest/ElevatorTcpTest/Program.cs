
using System;
using System.Net.Sockets;
using System.Text;

class Program
{
    static void Main()
    {
        try
        {
            using TcpClient client = new TcpClient();

            Console.WriteLine("Connecting to LabVIEW...");

            client.Connect("127.0.0.1", 5000);

            Console.WriteLine("Connected!");

            NetworkStream stream = client.GetStream();

            string message = "FLOOR:2\n";
            byte[] data = Encoding.ASCII.GetBytes(message);

            stream.Write(data, 0, data.Length);

            Console.WriteLine("Sent: " + message.Trim());

            Console.WriteLine("Press Enter to disconnect.");
            Console.ReadLine();
        }
        catch (Exception ex)
        {
            Console.WriteLine("Connection error: " + ex.Message);
        }
    }
}
