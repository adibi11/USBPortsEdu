using System;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Threading;

class Program
{
    static void Main()
    {
        //Get the COM ports that contain "Telit" or "Modem" in their name
        var ports = FindComPortsByNameContains(new[] { "Telit", "Modem" });
        if (ports.Length == 0) ports = SerialPort.GetPortNames(); // fallback

        foreach (var port in ports.Distinct())
        {
            Console.WriteLine($"\n=== Testing {port} ===");
            //You can add your suspected baud rates and handshake settings here
            //Test the port with different baud rates and handshake settings

            
            //TestPort(port, 115200, useRtsCts: false);
            //TestPort(port, 115200, useRtsCts: true);

            TestPort(port, 19200, useRtsCts: false);
            TestPort(port, 19200, useRtsCts: true);
        }
    }
    // <summary>
    /// Tests a serial port with the specified baud rate and handshake settings.
    static void TestPort(string port, int baud, bool useRtsCts)
    {
        Console.WriteLine($"\n-- baud={baud}, handshake={(useRtsCts ? "RTS/CTS" : "None")} --");

        using var sp = new SerialPort(port, baud, Parity.None, 8, StopBits.One)
        {
            Handshake = useRtsCts ? Handshake.RequestToSend : Handshake.None,
            DtrEnable = true,
            ReadTimeout = 2500,
            WriteTimeout = 2500,
            NewLine = "\r\n",
            Encoding = System.Text.Encoding.ASCII
        };
        if (!useRtsCts) sp.RtsEnable = true; // לא נוגעים ב-RTS כשHandshake=RequestToSend

        try
        {
            sp.Open();
            Thread.Sleep(400);
            sp.DiscardInBuffer(); sp.DiscardOutBuffer();

            Console.WriteLine($"Lines: CTS={sp.CtsHolding} DSR={sp.DsrHolding} CD={sp.CDHolding}");

            // 0)
            // Check if AT mode is available by sending a simple command
            if (SendAndPrintRaw(sp, "AT\r\n", "AT (probe)", 300));

            // 1) Escape Data mode to Command mode
            Console.WriteLine("Escaping to command mode (+++ with guard)...");
            Thread.Sleep(700); sp.Write("+++"); Thread.Sleep(700);
            sp.DiscardInBuffer(); sp.DiscardOutBuffer();

            // 2) Try send an ATR command to get the AT response
            if (!SendAndPrintRaw(sp, "ATR\r", "ATR", 400))
            {
                Console.WriteLine("No response to ATR.");
            }
            ScanSRegisters(sp,
                 specific: new[] { 200, 206, 252 },   // קודם ננסה את המוכרים מהמערכת שלך
                 rangeStart: 0,                       // ואח"כ נסרוק טווח רחב
                 rangeEnd: 300,
                 perQueryWaitMs: 180);
            // 3) Send some AT commands to check the modem status
            SendAndPrintRaw(sp, "ATS200?\r", "ATS200?");
            SendAndPrintRaw(sp, "ATS206?\r", "ATS206?");
            SendAndPrintRaw(sp, "ATS252?\r", "ATS252?");


            // 4) Try to send an ATO command to return to online mode
            SendAndPrintRaw(sp, "ATO\r", "ATO", 400);

            Console.WriteLine("Done.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Open/IO error: {ex.Message}");
        }
    }


    static bool SendAndPrintRaw(SerialPort sp, string cmd, string label, int waitMs = 200)
    {
        try
        {
            sp.DiscardInBuffer();
            sp.Write(cmd);
            var s = ReadUntilIdle(sp, waitMs);
            if (!string.IsNullOrEmpty(s))
            {
                Console.WriteLine($"{label} -> {Visible(s)}");
                return true;
            }
            else
            {
                Console.WriteLine($"{label} -> <no data>");
                return false;
            }
        }
        catch (TimeoutException)
        {
            Console.WriteLine($"{label} -> <timeout>");
            return false;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{label} -> <error> {ex.Message}");
            return false;
        }
    }

    // קורא בבקים קצרים עד שאין יותר נתונים או שהגיע timeout קטן פנימי
    static string ReadUntilIdle(SerialPort sp, int settleMs)
    {
        var sb = new System.Text.StringBuilder();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int idleMs = 0;
        while (sw.ElapsedMilliseconds < sp.ReadTimeout)
        {
            try
            {
                var chunk = sp.ReadExisting();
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
            catch { break; }
        }
        return sb.ToString();
    }

    static string Visible(string s) =>
        s.Replace("\r", "\\r").Replace("\n", "\\n").Trim();

    static string[] FindComPortsByNameContains(string[] needles)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT * FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
            return searcher.Get()
                .Cast<ManagementObject>()
                .Select(mo => mo["Name"]?.ToString() ?? "")
                .Where(name => needles.Any(n => name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0))
                .Select(name =>
                {
                    var i = name.LastIndexOf("(COM", StringComparison.Ordinal);
                    return i >= 0 ? name.Substring(i + 1).Trim('(', ')') : null;
                })
                .Where(p => !string.IsNullOrEmpty(p))
                .Distinct()
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    static void ScanSRegisters(SerialPort sp, int[] specific, int rangeStart, int rangeEnd, int perQueryWaitMs = 150)
    {
        // Try get the current S-registers values
        if (specific != null && specific.Length > 0)
        {
            Console.WriteLine("Scanning specific S-registers...");
            foreach (var s in specific.Distinct().Where(x => x >= 0))
                QueryS(sp, s, perQueryWaitMs);
        }

        // Scanning a range of S-registers
        Console.WriteLine($"Scanning S-registers range ATS{rangeStart}? .. ATS{rangeEnd}? (read-only)...");
        for (int i = rangeStart; i <= rangeEnd; i++)
            QueryS(sp, i, perQueryWaitMs);

        static void QueryS(SerialPort sp, int sNum, int waitMs)
        {
            var cmd = $"ATS{sNum}?\r";
            try
            {
                sp.DiscardInBuffer();
                sp.Write(cmd);

                // קורא עד שהקו "שקט" מעט, כדי לתפוס גם תגובה בלי \n
                var resp = ReadUntilIdle(sp, waitMs);
                if (string.IsNullOrWhiteSpace(resp)) return;

                var vis = Visible(resp);

                // מסננים דברים שאין בהם מידע (ERROR או ריק)
                if (vis.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0) return;

                // מדפיסים רק אם יש באמת תשובה "עניינית"
                Console.WriteLine($"ATS{sNum}? -> {vis}");
            }
            catch { /* מתעלמים משגיאה נקודתית וממשיכים לסרוק */ }
        }
    }

}
