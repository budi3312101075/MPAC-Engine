using System;
using System.Net.Sockets;

class PlcConnectionTest
{
    public static void Test()
    {
        try
        {
            TcpClient client =
                new TcpClient();

            client.Connect(
                "192.168.0.11",
                8500);

            Console.WriteLine(
                "PLC Connected");

            client.Close();
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                ex.Message);
        }
    }
}