using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO.Ports;

namespace USBPortsEdu
{
    public class TelitTester
    {
        private SerialPort _serialPort;
        const string Ending = "\r";
        public TelitTester(string portName, int baudRate = 19200)
        {
            _serialPort = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
            {
                Handshake = Handshake.None,
                DtrEnable = true,
                RtsEnable = true,
                ReadTimeout = 2500,
                WriteTimeout = 2500,
                NewLine = Ending,
                Encoding = System.Text.Encoding.ASCII
            };
            Console.WriteLine($"Opening port {portName} at {baudRate} baud...");
            _serialPort.Open();
            Thread.Sleep(400);
            _serialPort.DiscardInBuffer(); _serialPort.DiscardOutBuffer();
        }

        /// <summary>
        /// Tests the connection to the Telit device by sending escape sequences and AT commands
        /// </summary>
        /// <returns>
        /// True if connection test is successful, false otherwise
        /// </returns>
        /// <remarks>
        /// The sequence of operations is:
        /// 1. Enter command mode with +++ (requires guard times)
        /// 2. Send ATR command to test responsiveness
        /// 3. Send ATO command to exit command mode
        /// 4. Verify response contains "OK"
        /// Guard times are implemented between commands to ensure reliable operation
        /// </remarks>
        public bool TestConnection()
        {
            try
            {
                // Increase timeout temporarily for connection test
                int originalTimeout = _serialPort.ReadTimeout;
                _serialPort.ReadTimeout = 5000; // 5 seconds timeout for connection test

                Console.WriteLine("Testing connection...");

                // Step 1: Send escape sequence to enter command mode
                Console.WriteLine("Sending escape sequence...");
                Task.Delay(1000).Wait();  // Pre-escape sequence guard time
                SendCommand("+++");
                Task.Delay(1000).Wait();  // Post-escape sequence guard time
                
                string response = ReadUntilIdle(300);
                Console.WriteLine($"Escape sequence sent with {response}");
                
                // Step 2: Send ATR command to test device responsiveness
                Console.WriteLine("Sending ATR command...");
                _serialPort.DiscardInBuffer();
                Task.Delay(500).Wait();   // Pre-command guard time
                SendAt("ATR");
                Task.Delay(700).Wait();   // Post-command guard time
                
                response = ReadUntilIdle(200);
                Console.WriteLine($"ATR command sent, {response}");

                // Step 3: Send ATO command to exit command mode
                _serialPort.DiscardInBuffer();
                Task.Delay(500).Wait();   // Pre-command guard time
                SendAt("ATO");
                Task.Delay(700).Wait();   // Post-command guard time
                
                response = ReadUntilIdle(200);
                Console.WriteLine($"ATO command sent, {response}");

                // Step 4: Final verification
                _serialPort.DiscardInBuffer();
                Task.Delay(500).Wait();   // Pre-command guard time
                SendAt("+++");
                Task.Delay(500).Wait();   // Wait for response
                
                response = ReadUntilIdle(300);
                
                // Restore original timeout
                _serialPort.ReadTimeout = originalTimeout;
                
                return response.Contains("OK");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Connection test failed: {ex.Message}");
                return false;
            }
        }

        private string TryReadResponseWithRetry(int retryCount = 3)
        {
            for (int i = 0; i < retryCount; i++)
            {
                try
                {
                    return ReadResponse();
                }
                catch (TimeoutException)
                {
                    if (i == retryCount - 1)
                        return "TIMEOUT";
                    
                    Task.Delay(100).Wait(); // Small delay before retry
                    _serialPort.DiscardInBuffer();
                }
            }
            return "NO RESPONSE";
        }

        public void HandleCommand(string command)
        {
            Console.WriteLine($"Sending: {command}");
            SendAt(command);
            var resp = ReadUntilIdle(250);
            Console.WriteLine($"Response: {resp.Replace("\r", "\\r").Replace("\n", "\\n")}");
        }


        public void SendCommand(string command)
        {
            if (!_serialPort.IsOpen)
                throw new InvalidOperationException("Serial port is not open.");

            Console.WriteLine($"[DEBUG] Sending: {command}");
            if (command.Equals("+++"))
                _serialPort.Write(command);
            else
            {
                if (new string[] { "ATR\r", "ATO\r" }.Contains(command))
                {
                    Task.Delay(1000).Wait();
                    _serialPort.WriteLine(command);
                    Console.WriteLine($"[DEBUG] Written command with new line: {command}");
                }
                else
                {
                    _serialPort.Write(command);
                    Console.WriteLine($"[DEBUG] Written command without new line: {command}");
                }
            }

        }

        public string ReadResponse()
        {
            if (_serialPort.IsOpen)
            {
                return this.ReadResponseUntilIdle();
            }
            else
            {
                throw new InvalidOperationException("Serial port is not open.");
            }
        }

        public string ReadResponseUntilIdle(int settleMs = 200)
        {
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int idleMs = 0;

            while (sw.ElapsedMilliseconds < _serialPort.ReadTimeout)
            {
                var chunk = _serialPort.ReadExisting();
                if (!string.IsNullOrEmpty(chunk))
                {
                    sb.Append(chunk);
                    idleMs = 0;
                }
                else
                {
                    Thread.Sleep(30);
                    idleMs += 30;
                    if (idleMs >= settleMs) break;
                }
            }
            return sb.ToString();
        }

        public void Close()
        {
            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }
        }

        private void SendAt(string cmd)
        {
            if (!_serialPort.IsOpen) throw new InvalidOperationException("Port closed");
            _serialPort.DiscardInBuffer();
            if (cmd == "+++")
            {
                _serialPort.Write("+++");
                return;
            }
  
            if (!cmd.EndsWith("\r")) cmd += "\r";
            _serialPort.Write(cmd);
        }

        private string ReadUntilIdle(int settleMs = 200)
        {
            var sb = new StringBuilder();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int idleMs = 0;
            while (sw.ElapsedMilliseconds < _serialPort.ReadTimeout)
            {
                var chunk = _serialPort.ReadExisting();
                if (!string.IsNullOrEmpty(chunk))
                {
                    sb.Append(chunk);
                    idleMs = 0;
                }
                else
                {
                    Thread.Sleep(30);
                    idleMs += 30;
                    if (idleMs >= settleMs) break;
                }
            }
            return sb.ToString();
        }


        public static void Run()
        {
            bool exit = false;
            while (!exit)
            {
                Console.WriteLine("Availble connections:");
                var ports = SerialPort.GetPortNames();
                for(int i = 0; i <ports.Length;i++)
                {
                    Console.WriteLine($"{ports[i]}");
                }

                Console.Write("Enter COM port (e.g., COM3) or 'exit' to quit: ");
                string portName = Console.ReadLine();
                if (portName.ToLower() == "exit")
                {
                    exit = true;
                    continue;
                }
                try
                {
                    var tester = new TelitTester(portName);
                    if (tester.TestConnection())
                    {
                        Console.WriteLine("Connection successful. You can now enter commands.");
                        bool commandMode = true;
                        while (commandMode)
                        {
                            Console.Write("Enter command (or 'exit' to quit, 'back' to change port): ");
                            string command = Console.ReadLine();
                            if (command.ToLower() == "exit")
                            {
                                exit = true;
                                commandMode = false;
                                tester.Close();
                            }
                            else if (command.ToLower() == "back")
                            {
                                commandMode = false;
                                tester.Close();
                            }
                            else
                            {
                                tester.HandleCommand(command);
                            }
                        }
                    }
                    else
                    {
                        Console.WriteLine("Failed to establish connection. Please check the port and try again.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error: {ex.Message}");
                }
            }
        }
    }
}
