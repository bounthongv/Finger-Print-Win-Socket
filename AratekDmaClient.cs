using System;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace FingerBridgeApp
{
    public class AratekDmaClient : IDisposable
    {
        private readonly string _hostname;
        private readonly int _port;
        private TcpClient? _client;
        private NetworkStream? _stream;

        public AratekDmaClient(string hostname = "127.0.0.1", int port = 7934)
        {
            _hostname = hostname;
            _port = port;
        }

        public async Task ConnectAsync()
        {
            _client = new TcpClient();
            await _client.ConnectAsync(_hostname, _port);
            _stream = _client.GetStream();
            Console.WriteLine($"Connected to Aratek DMA service at {_hostname}:{_port}");
        }

        public void Disconnect()
        {
            _stream?.Close();
            _client?.Close();
            _stream = null;
            _client = null;
            Console.WriteLine("Disconnected from Aratek DMA service.");
        }

        public async Task<JsonDocument> SendCommandAsync(object command)
        {
            if (_stream == null)
            {
                throw new InvalidOperationException("Not connected to DMA service.");
            }

            string jsonCommand = JsonSerializer.Serialize(command);
            byte[] data = Encoding.UTF8.GetBytes(jsonCommand + "\n"); // Add newline as per protocol
            await _stream.WriteAsync(data, 0, data.Length);

            byte[] buffer = new byte[4096];
            int bytesRead = await _stream.ReadAsync(buffer, 0, buffer.Length);
            string jsonResponse = Encoding.UTF8.GetString(buffer, 0, bytesRead);

            return JsonDocument.Parse(jsonResponse);
        }

        // Example DMA Commands (based on documentation)
        public async Task<JsonDocument> BmpToRaw(string bmpFilePath)
        {
            var command = new
            {
                RequestType = 11, // BmpToRaw
                BmpFilePath = bmpFilePath
            };
            return await SendCommandAsync(command);
        }

        public async Task<JsonDocument> FeatureExtract(string rawDataFilePath, int featureFormat)
        {
            var command = new
            {
                RequestType = 27, // CID_Alg_FeatureExtract
                RawDataFilePath = rawDataFilePath,
                FeatureFormat = featureFormat
            };
            return await SendCommandAsync(command);
        }

        public async Task<JsonDocument> GeneralizeTemplate(string featureDataFilePath)
        {
            var command = new
            {
                RequestType = 8, // GeneralizeTemplate
                FeatureDataFilePath = featureDataFilePath
            };
            return await SendCommandAsync(command);
        }

        public async Task<JsonDocument> Verify(string template1FilePath, string template2FilePath, int securityLevel)
        {
            var command = new
            {
                RequestType = 9, // Verify
                Template1FilePath = template1FilePath,
                Template2FilePath = template2FilePath,
                SecurityLevel = securityLevel
            };
            return await SendCommandAsync(command);
        }

        public void Dispose()
        {
            _stream?.Close();
            _client?.Close();
        }
    }
}