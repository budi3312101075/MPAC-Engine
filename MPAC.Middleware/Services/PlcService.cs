using System;
using System.Net.Sockets;
using System.Text;

namespace MPAC.Middleware.Services
{
    public class PlcService
    {
        public bool TestConnection(
            string ipAddress,
            int portNumber)
        {
            try
            {
                using (TcpClient client =
                    new TcpClient())
                {
                    client.Connect(
                        ipAddress,
                        portNumber);

                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public string SendCommand(
            string ipAddress,
            int portNumber,
            string command)
        {
            using (TcpClient client =
                new TcpClient())
            {
                client.Connect(
                    ipAddress,
                    portNumber);

                NetworkStream stream =
                    client.GetStream();

                byte[] request =
                    Encoding.ASCII.GetBytes(
                        command);

                stream.Write(
                    request,
                    0,
                    request.Length);

                System.Threading.Thread.Sleep(200);

                byte[] buffer =
                    new byte[1024];

                stream.ReadTimeout = 3000;

                int length =
                    stream.Read(
                        buffer,
                        0,
                        buffer.Length);

                Console.WriteLine(
                    $"Bytes Received = {length}");

                return Encoding.ASCII.GetString(
                    buffer,
                    0,
                    length);
            }
        }
        public int ReadDM(string ipAddress, int portNumber, string dmAddress)
        {
            string command =
                $"RDS {dmAddress}.U 1\r";

            string response =
                SendCommand(
                    ipAddress,
                    portNumber,
                    command);

            response = response.Trim();

            return Convert.ToInt32(response);
        }
    }
}