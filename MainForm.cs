#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using MySqlConnector;
using System.Linq;
using System.Threading;

using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Text.Json;
using System.Runtime.ExceptionServices;

public class FingerprintGuiApp : Form
{
    #region UI Controls and Properties
    private TextBox personIdTextBox;
    private ComboBox fingerSelector;
    private Button captureButton;
    private Button captureAndVerifyButton;
    private CheckBox verificationModeCheckbox;
    private PictureBox previewBox;
    private Label statusLabel;
    private Button matchButton;
    private Button testConnectionButton;

    private NotifyIcon trayIcon;
    private ContextMenuStrip trayMenu;
    private Button? connectButton;
    private bool _isHeadlessMode = false;
    private AratekDmaClient? _dmaClient; // Add DMA client instance
    #endregion

    #region Helper Classes for API
    public class CaptureRequest
    {
        public string? person_id { get; set; }
        public int finger_index { get; set; }
        public string? member { get; set; }
    }

    public class VerifyRequest
    {
        public string? person_id { get; set; }
        public int finger_index { get; set; }
        public string? member { get; set; }
    }
    #endregion

    public struct CaptureResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public FingerprintGuiApp(bool headlessMode = false)
    {
        _isHeadlessMode = headlessMode;
        string exePath = Environment.ProcessPath ?? string.Empty;
        string exeDir = System.IO.Path.GetDirectoryName(exePath) ?? string.Empty;


        if (!_isHeadlessMode)
        {
            InitializeComponent();
        }

        // Initialize DMA client
        _dmaClient = new AratekDmaClient();

        // Asynchronous initialization handled in a separate method
        _ = InitializeAppAsync();

        StartBridgeServer();
        StartHttpServer();

        if (!_isHeadlessMode && this.WindowState == FormWindowState.Minimized)
        {
            this.Hide();
        }
    }

    public async Task InitializeAppAsync()
    {
        bool connected = await InitializeDeviceAsync();
        if (!_isHeadlessMode)
        {
            if (!connected)
            {
                DisableControlsUntilConnected();
                connectButton!.Enabled = true;
            }
            else
            {
                connectButton!.Enabled = false;
                EnableControlsAfterConnected();
                UpdateButtonStates();
            }
        }
    }

    #region HTTP Server Implementation
    private void StartHttpServer()
    {
        Task.Run(async () =>
        {
            HttpListener listener = new HttpListener();
            listener.Prefixes.Add("http://localhost:5001/");
            listener.Start();
            Console.WriteLine("🚀 HTTP REST API server started on http://localhost:5001/");

            while (true)
            {
                try
                {
                    HttpListenerContext context = await listener.GetContextAsync();
                    await ProcessHttpRequest(context);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"🔥 HTTP Server error: {ex.Message}");
                }
            }
        });
    }

    private async Task ProcessHttpRequest(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;
        HttpListenerResponse response = context.Response;
        string responseString = "";
        int statusCode = 200;

        try
        {
            string? route = request.Url?.AbsolutePath;
            string method = request.HttpMethod;
            Console.WriteLine($"[HTTP] Request: {method} {route}");

            object? responseData = null;

            try
            {
                switch (route)
                {
                    case "/match":
                        if (method == "POST")
                        {
                            var matchResult = await PerformMatch();
                            responseData = new { success = matchResult.Success, message = matchResult.Message, person_id = matchResult.PersonId, finger_index = matchResult.FingerIndex, score = matchResult.Score };
                        }
                        else { statusCode = 405; responseData = new { error = "Method Not Allowed" }; }
                        break;

                    case "/capture":
                        if (method == "POST")
                        {
                            Console.WriteLine("[HTTP] Processing /capture request...");
                            string body = await new StreamReader(request.InputStream).ReadToEndAsync();
                            Console.WriteLine($"[HTTP] Request body: {body}");
                            var captureRequest = JsonSerializer.Deserialize<CaptureRequest>(body);
                            if (captureRequest != null && captureRequest.person_id != null)
                            {
                                Console.WriteLine("[HTTP] Calling CaptureAndSaveWithResult...");
                                var result = await CaptureAndSaveWithResult(captureRequest.person_id, captureRequest.finger_index, captureRequest.member ?? "prisoner");
                                Console.WriteLine($"[HTTP] CaptureAndSaveWithResult returned: {result.Message}");
                                responseData = new { success = result.Success, message = result.Message };
                            }
                            else { statusCode = 400; responseData = new { error = "Invalid request body" }; }
                        }
                        else { statusCode = 405; responseData = new { error = "Method Not Allowed" }; }
                        break;

                    case "/verify":
                        if (method == "POST")
                        {
                            string body = await new StreamReader(request.InputStream).ReadToEndAsync();
                            var verifyRequest = JsonSerializer.Deserialize<VerifyRequest>(body);
                            if (verifyRequest != null && verifyRequest.person_id != null)
                            {
                                var result = await CaptureAndVerifyUsingMatch(verifyRequest.person_id, verifyRequest.finger_index, verifyRequest.member ?? "prisoner");
                                responseData = new { success = result.Success, message = result.Message, score = result.Score, threshold = result.Threshold };
                            }
                            else { statusCode = 400; responseData = new { error = "Invalid request body" }; }
                        }
                        else { statusCode = 405; responseData = new { error = "Method Not Allowed" }; }
                        break;

                    case "/get-image":
                        if (method == "GET")
                        {
                            var personId = request.QueryString["person_id"];
                            var fingerIndexStr = request.QueryString["finger_index"];
                            var member = request.QueryString["member"] ?? "prisoner";
                            if (personId != null && int.TryParse(fingerIndexStr, out int fingerIndex))
                            {
                                byte[]? bmpBytes = LoadBmpFromDatabase(personId, fingerIndex, member);
                                if (bmpBytes != null)
                                {
                                    responseData = new { image_base64 = Convert.ToBase64String(bmpBytes) };
                                }
                                else { statusCode = 404; responseData = new { error = "Image not found" }; }
                            }
                            else { statusCode = 400; responseData = new { error = "Missing or invalid query parameters" }; }
                        }
                        else { statusCode = 405; responseData = new { error = "Method Not Allowed" }; }
                        break;

                    default:
                        statusCode = 404;
                        responseData = new { error = "Not Found" };
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"🔥🔥🔥 An exception occurred during HTTP request processing: {ex.ToString()}");
                statusCode = 500;
                responseData = new { error = string.Format("Internal Server Error: {0}", ex.Message) };
            }

            responseString = JsonSerializer.Serialize(responseData, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true });
        }
        catch (Exception ex)
        {
            statusCode = 500;
            responseString = JsonSerializer.Serialize(new { error = string.Format("Internal Server Error: {0}", ex.Message) });
            Console.WriteLine($"[HTTP] Exception: {ex.ToString()}");
        }
        finally
        {
            response.ContentType = "application/json";
            response.StatusCode = statusCode;
            byte[] buffer = Encoding.UTF8.GetBytes(responseString);
            await response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }
    }
    #endregion

    #region Core Fingerprint Logic
    private async Task<byte[]?> ConvertBmpToDmaTemplate(Bitmap bmp)
    {
        if (_dmaClient == null) return null;

        try
        {
            // Save BMP to a temporary file
            string tempBmpPath = Path.Combine(Path.GetTempPath(), $"temp_{Guid.NewGuid()}.bmp");
            bmp.Save(tempBmpPath, ImageFormat.Bmp);

            // 1. Convert BMP to Raw using DMA service
            var rawResponse = await _dmaClient.BmpToRaw(tempBmpPath);
            string? rawFilePath = rawResponse.RootElement.GetProperty("RawFilePath").GetString();
            int rawResult = rawResponse.RootElement.GetProperty("Result").GetInt32();

            File.Delete(tempBmpPath); // Clean up temp BMP

            if (rawResult != 0 || string.IsNullOrEmpty(rawFilePath))
            {
                Console.WriteLine($"❌ DMA BmpToRaw failed. Result: {rawResult}");
                return null;
            }

            // 2. Extract Feature from Raw using DMA service
            var featureResponse = await _dmaClient.FeatureExtract(rawFilePath, 4); // 4 for ANSI_378
            string? featureFilePath = featureResponse.RootElement.GetProperty("FeatureFilePath").GetString();
            int featureResult = featureResponse.RootElement.GetProperty("Result").GetInt32();

            File.Delete(rawFilePath); // Clean up temp Raw

            if (featureResult != 0 || string.IsNullOrEmpty(featureFilePath))
            {
                Console.WriteLine($"❌ DMA FeatureExtract failed. Result: {featureResult}");
                return null;
            }

            // 3. Generalize Template using DMA service
            var generalizeResponse = await _dmaClient.GeneralizeTemplate(featureFilePath);
            string? generalizedFeatureFilePath = generalizeResponse.RootElement.GetProperty("GeneralizedFeatureFilePath").GetString();
            int generalizeResult = generalizeResponse.RootElement.GetProperty("Result").GetInt32();

            File.Delete(featureFilePath); // Clean up temp Feature

            if (generalizeResult != 0 || string.IsNullOrEmpty(generalizedFeatureFilePath))
            {
                Console.WriteLine($"❌ DMA GeneralizeTemplate failed. Result: {generalizeResult}");
                return null;
            }

            // Read the generalized template data
            byte[] finalTemplate = await File.ReadAllBytesAsync(generalizedFeatureFilePath);
            File.Delete(generalizedFeatureFilePath); // Clean up temp Generalized Feature

            return finalTemplate;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Exception during DMA template conversion: {ex.ToString()}");
            return null;
        }
    }

    private async Task<Bitmap?> CaptureBmpFromScanner()
    {
        // For now, we will simulate capture or use existing native capture if handle is valid
        // DMA service does not currently expose a direct 'capture' command.
        Console.WriteLine("[Dummy Mode] No scanner found. Using a random fingerprint from the database as a simulated scan.");
        byte[]? randomBmpBytes = LoadRandomBmpFromDatabase();
        if (randomBmpBytes != null)
        {
            return new Bitmap(new MemoryStream(randomBmpBytes));
        }
        return null;
    }

    private byte[]? LoadRandomBmpFromDatabase()
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys");
            var cfg = LoadConfig(configPath);
            string connStr = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}";
            using var conn = new MySqlConnection(connStr);
            conn.Open();
            string query = "SELECT `image_bmp` FROM `fingerprint_templates` WHERE `image_bmp` IS NOT NULL ORDER BY RAND() LIMIT 1";
            using var cmd = new MySqlCommand(query, conn);
            byte[]? bmpBytes = (byte[]?)cmd.ExecuteScalar();
            if (bmpBytes != null)
            {
                string tempPath = Path.Combine(Path.GetTempPath(), "dummy_image.bmp");
                File.WriteAllBytes(tempPath, bmpBytes);
                Console.WriteLine($"[Debug] Saved dummy image to: {tempPath}");
            }
            return bmpBytes;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Error accessing database for dummy scan: {ex.Message}");
            return null;
        }
    }
    
    public async Task<(bool Success, string Message, double Score, double Threshold)> CaptureAndVerifyUsingMatch(string personId, int fingerIndex, string member = "prisoner")
    {
        byte[]? storedTemplate = LoadNativeTemplateFromDatabase(personId, fingerIndex, member);
        if (storedTemplate == null)
        {
            return (false, "❌ No stored fingerprint template found for this person/finger.", 0, 0);
        }

        Bitmap? liveBmp = await CaptureBmpFromScanner();
        if (liveBmp == null)
        {
            return (false, "❌ Failed to capture fingerprint image.", 0, 0);
        }

        try
        {
            byte[]? liveTemplate = await ConvertBmpToDmaTemplate(liveBmp);

            if (liveTemplate == null)
            {
                return (false, "❌ Failed to create DMA template for verification.", 0, 0);
            }

            // Save templates to temporary files for DMA Verify command
            string storedTemplatePath = Path.Combine(Path.GetTempPath(), $"stored_{Guid.NewGuid()}.bin");
            string liveTemplatePath = Path.Combine(Path.GetTempPath(), $"live_{Guid.NewGuid()}.bin");
            await File.WriteAllBytesAsync(storedTemplatePath, storedTemplate);
            await File.WriteAllBytesAsync(liveTemplatePath, liveTemplate);

            int nSecurityLevel = 4; // Recommended security level
            var verifyResponse = await _dmaClient!.Verify(storedTemplatePath, liveTemplatePath, nSecurityLevel);
            int verifyResult = verifyResponse.RootElement.GetProperty("Result").GetInt32();
            int similarity = verifyResponse.RootElement.GetProperty("Similarity").GetInt32();

            File.Delete(storedTemplatePath); // Clean up temp files
            File.Delete(liveTemplatePath); // Clean up temp files

            if (verifyResult != 0)
            {
                return (false, string.Format("❌ DMA verification failed with code: {0}", verifyResult), 0, 0);
            }

            double score = similarity;
            double adaptiveThreshold = GetAdaptiveThresholdForVerification(member);
            bool success = score >= adaptiveThreshold;
            string resultMessage = success ? string.Format("✅ Match! Score: {0:F2}, Threshold: {1:F2}", score, adaptiveThreshold) : string.Format("❌ No Match. Score: {0:F2}, Threshold: {1:F2}", score, adaptiveThreshold);
            
            return (success, resultMessage, score, adaptiveThreshold);
        }
        catch (Exception ex)
        {
            return (false, string.Format("❌ Verification exception: {0}", ex.Message), 0, 0);
        }
    }
    
    public async Task<CaptureResult> CaptureAndSaveWithResult(string personId, int fingerIndex, string member = "prisoner")
    {
        Bitmap? liveBmp = await CaptureBmpFromScanner();
        if (liveBmp == null)
        {
            return new CaptureResult { Success = false, Message = "❌ Capture failed. Please try again." };
        }

        byte[]? dmaTemplate = await ConvertBmpToDmaTemplate(liveBmp);

        if (dmaTemplate == null)
        {
            return new CaptureResult { Success = false, Message = "❌ Failed to create DMA template from captured fingerprint." };
        }

        using MemoryStream ms = new MemoryStream();
        liveBmp.Save(ms, ImageFormat.Bmp);
        byte[] bmpBytes = ms.ToArray();

        try
        {
            InsertFingerprintToDatabase(personId, fingerIndex, bmpBytes, dmaTemplate, member);
            string message = string.Format("✅ Successfully captured and saved {0}.", FingerIndexToString(fingerIndex));
            return new CaptureResult { Success = true, Message = message };
        }
        catch (Exception ex)
        {
            return new CaptureResult { Success = false, Message = string.Format("❌ Failed to save fingerprint: {0}", ex.Message) };
        }
    }

    public async Task<(bool Success, string Message, string PersonId, int FingerIndex, double Score)> PerformMatch()
    {
        Bitmap? liveBmp = await CaptureBmpFromScanner();
        if (liveBmp == null)
        {
            return (false, "❌ Failed to capture fingerprint image.", "", 0, 0);
        }

        byte[]? probeTemplate = await ConvertBmpToDmaTemplate(liveBmp);

        if (probeTemplate == null)
        {
            return (false, "❌ Failed to create DMA template from captured fingerprint.", "", 0, 0);
        }

        var candidates = LoadAllNativeFingerprintTemplates();
        if (candidates.Count == 0)
        {
            return (false, "No fingerprints in the database to match against.", "", 0, 0);
        }

        var allMatches = new List<dynamic>();
        int nSecurityLevel = 4; // Recommended security level

        string probeTemplatePath = Path.Combine(Path.GetTempPath(), $"probe_{Guid.NewGuid()}.bin");
        await File.WriteAllBytesAsync(probeTemplatePath, probeTemplate);

        foreach (var candidate in candidates)
        {
            string candidateTemplatePath = Path.Combine(Path.GetTempPath(), $"candidate_{Guid.NewGuid()}.bin");
            await File.WriteAllBytesAsync(candidateTemplatePath, candidate.Template);

            var verifyResponse = await _dmaClient!.Verify(probeTemplatePath, candidateTemplatePath, nSecurityLevel);
            int verifyResult = verifyResponse.RootElement.GetProperty("Result").GetInt32();
            int similarity = verifyResponse.RootElement.GetProperty("Similarity").GetInt32();

            File.Delete(candidateTemplatePath); // Clean up temp file

            if (verifyResult == 0)
            {
                allMatches.Add(new { PersonId = candidate.PersonId, FingerIndex = candidate.FingerIndex, Score = (double)similarity });
            }
        }

        File.Delete(probeTemplatePath); // Clean up temp file

        var bestMatch = allMatches.OrderByDescending(x => x.Score).FirstOrDefault();
        double adaptiveThreshold = GetAdaptiveThreshold(allMatches, candidates.Count);

        if (bestMatch != null && bestMatch.Score > adaptiveThreshold)
        {
            string resultMessage = string.Format("✅ Match: {0}, Finger: {1}, Score: {2:F2}, Threshold: {3:F2}", bestMatch.PersonId, FingerIndexToString(bestMatch.FingerIndex), bestMatch.Score, adaptiveThreshold);
            return (true, resultMessage, bestMatch.PersonId, bestMatch.FingerIndex, bestMatch.Score);
        }
        else
        {
            string resultMessage = string.Format("❌ No good match found. Best score = {0:F2}, Threshold: {1:F2}", (bestMatch != null ? bestMatch.Score : 0), adaptiveThreshold);
            return (false, resultMessage, "", 0, 0);
        }
    }
    #endregion

    #region Helper and UI Methods
    private void InitializeComponent()
    {
        this.SuspendLayout();
        // 
        // personIdTextBox
        // 
        this.personIdTextBox = new System.Windows.Forms.TextBox();
        this.personIdTextBox.Location = new System.Drawing.Point(100, 60);
        this.personIdTextBox.Name = "personIdTextBox";
        this.personIdTextBox.Size = new System.Drawing.Size(120, 23);
        this.personIdTextBox.TabIndex = 1;
        // 
        // fingerSelector
        // 
        this.fingerSelector = new System.Windows.Forms.ComboBox();
        this.fingerSelector.FormattingEnabled = true;
        this.fingerSelector.Location = new System.Drawing.Point(30, 90);
        this.fingerSelector.Name = "fingerSelector";
        this.fingerSelector.Size = new System.Drawing.Size(200, 23);
        this.fingerSelector.TabIndex = 2;
        for (int i = 1; i <= 10; i++)
            fingerSelector.Items.Add(FingerIndexToString(i));
        fingerSelector.SelectedIndex = 0;
        // 
        // captureButton
        // 
        this.captureButton = new System.Windows.Forms.Button();
        this.captureButton.Location = new System.Drawing.Point(250, 90);
        this.captureButton.Name = "captureButton";
        this.captureButton.Size = new System.Drawing.Size(180, 23);
        this.captureButton.TabIndex = 3;
        this.captureButton.Text = "Capture Fingerprint";
        this.captureButton.UseVisualStyleBackColor = true;
        this.captureButton.Click += new System.EventHandler(this.CaptureButton_Click);
        // 
        // captureAndVerifyButton
        // 
        this.captureAndVerifyButton = new System.Windows.Forms.Button();
        this.captureAndVerifyButton.Location = new System.Drawing.Point(250, 120);
        this.captureAndVerifyButton.Name = "captureAndVerifyButton";
        this.captureAndVerifyButton.Size = new System.Drawing.Size(180, 23);
        this.captureAndVerifyButton.TabIndex = 4;
        this.captureAndVerifyButton.Text = "Capture and Verify Finger";
        this.captureAndVerifyButton.UseVisualStyleBackColor = true;
        this.captureAndVerifyButton.Click += new System.EventHandler(this.CaptureAndVerifyButton_Click);
        // 
        // verificationModeCheckbox
        // 
        this.verificationModeCheckbox = new System.Windows.Forms.CheckBox();
        this.verificationModeCheckbox.AutoSize = true;
        this.verificationModeCheckbox.Location = new System.Drawing.Point(250, 60);
        this.verificationModeCheckbox.Name = "verificationModeCheckbox";
        this.verificationModeCheckbox.Size = new System.Drawing.Size(123, 19);
        this.verificationModeCheckbox.TabIndex = 5;
        this.verificationModeCheckbox.Text = "Verification Mode";
        this.verificationModeCheckbox.UseVisualStyleBackColor = true;
        this.verificationModeCheckbox.CheckedChanged += new System.EventHandler(this.VerificationModeCheckbox_CheckedChanged);
        // 
        // previewBox
        // 
        this.previewBox = new System.Windows.Forms.PictureBox();
        this.previewBox.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
        this.previewBox.Location = new System.Drawing.Point(30, 170);
        this.previewBox.Name = "previewBox";
        this.previewBox.Size = new System.Drawing.Size(320, 240);
        this.previewBox.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
        this.previewBox.TabIndex = 6;
        this.previewBox.TabStop = false;
        // 
        // statusLabel
        // 
        this.statusLabel = new System.Windows.Forms.Label();
        this.statusLabel.AutoSize = true;
        this.statusLabel.Location = new System.Drawing.Point(30, 420);
        this.statusLabel.Name = "statusLabel";
        this.statusLabel.Size = new System.Drawing.Size(39, 15);
        this.statusLabel.TabIndex = 7;
        this.statusLabel.Text = "Ready";
        // 
        // matchButton
        // 
        this.matchButton = new System.Windows.Forms.Button();
        this.matchButton.Location = new System.Drawing.Point(250, 150);
        this.matchButton.Name = "matchButton";
        this.matchButton.Size = new System.Drawing.Size(180, 23);
        this.matchButton.TabIndex = 8;
        this.matchButton.Text = "Capture and Match";
        this.matchButton.UseVisualStyleBackColor = true;
        this.matchButton.Click += new System.EventHandler(this.matchButton_Click);
        // 
        // testConnectionButton
        // 
        this.testConnectionButton = new System.Windows.Forms.Button();
        this.testConnectionButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
        this.testConnectionButton.Location = new System.Drawing.Point(330, 10);
        this.testConnectionButton.Name = "testConnectionButton";
        this.testConnectionButton.Size = new System.Drawing.Size(150, 30);
        this.testConnectionButton.TabIndex = 9;
        this.testConnectionButton.Text = "Test DB Connection";
        this.testConnectionButton.UseVisualStyleBackColor = true;
        this.testConnectionButton.Click += new System.EventHandler(this.TestConnectionButton_Click);
        // 
        // connectButton
        // 
        this.connectButton = new System.Windows.Forms.Button();
        this.connectButton.Location = new System.Drawing.Point(30, 20);
        this.connectButton.Name = "connectButton";
        this.connectButton.Size = new System.Drawing.Size(150, 25);
        this.connectButton.TabIndex = 10;
        this.connectButton.Text = "Connect to Device";
        this.connectButton.UseVisualStyleBackColor = true;
        this.connectButton.Click += new System.EventHandler(this.ConnectButton_Click);
        //
        // Tray Menu
        //
        this.trayMenu = new ContextMenuStrip();
        this.trayMenu.Items.AddRange(new ToolStripItem[] {
            new ToolStripMenuItem("Open", null, this.OnTrayOpenClicked),
            new ToolStripMenuItem("Exit", null, this.OnTrayExitClicked),
            new ToolStripSeparator(),
            new ToolStripMenuItem("About", null, this.OnTrayAboutClicked)
        });
        //
        // Tray Icon
        //
        this.trayIcon = new NotifyIcon();
        this.trayIcon.Text = "Fingerprint Capture & Verification App";
        this.trayIcon.Icon = new Icon("fingerprint.ico");
        this.trayIcon.ContextMenuStrip = this.trayMenu;
        this.trayIcon.Visible = true;
        this.trayIcon.DoubleClick += OnTrayIconDoubleClick;
        // 
        // FingerprintGuiApp
        // 
        this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
        this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        this.ClientSize = new System.Drawing.Size(484, 461);
        this.Controls.Add(this.connectButton);
        this.Controls.Add(this.testConnectionButton);
        this.Controls.Add(this.matchButton);
        this.Controls.Add(this.statusLabel);
        this.Controls.Add(this.previewBox);
        this.Controls.Add(this.verificationModeCheckbox);
        this.Controls.Add(this.captureAndVerifyButton);
        this.Controls.Add(this.captureButton);
        this.Controls.Add(this.fingerSelector);
        this.Controls.Add(this.personIdTextBox);
        this.Controls.Add(new Label { Text = "Person ID:", Left = 30, Top = 60, Width = 70 });
        this.Name = "FingerprintGuiApp";
        this.Text = "Fingerprint Capture & Verification App";
        this.Icon = new Icon("fingerprint.ico");
        ((System.ComponentModel.ISupportInitialize)(this.previewBox)).EndInit();
        this.ResumeLayout(false);
        this.PerformLayout();
    }
    private async Task<bool> InitializeDeviceAsync()
    {
        try
        {
            await _dmaClient!.ConnectAsync(); // Connect to DMA service
            UpdateStatus("Connected to DMA service.");
            return true;
        }
        catch (Exception ex)
        {
            UpdateStatus($"Failed to connect to DMA service: {ex.Message}");
            return false;
        }
    }
    private void UpdateStatus(string text) { if (!_isHeadlessMode && statusLabel != null) { statusLabel.Text = text; } Console.WriteLine($"[Status] {text}"); }
    private void TestConnectionButton_Click(object? sender, EventArgs e) { try { string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys"); var cfg = LoadConfig(configPath); string connStr = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}"; using var conn = new MySqlConnection(connStr); conn.Open(); MessageBox.Show("✅ MySQL connection successful!", "Connection Test", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch (Exception ex) { MessageBox.Show($"❌ Connection failed:\n" + ex.Message, "Connection Test", MessageBoxButtons.OK, MessageBoxIcon.Error); } }
    private void StartBridgeServer() { Task.Run(() => { TcpListener listener = new TcpListener(IPAddress.Loopback, 8123); listener.Start(); Console.WriteLine("🔌 Fingerprint bridge server started on port 8123"); while (true) { try { using TcpClient client = listener.AcceptTcpClient(); using NetworkStream stream = client.GetStream(); using StreamReader reader = new StreamReader(stream, Encoding.UTF8); using StreamWriter writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true }; string? line = reader.ReadLine(); if (string.IsNullOrWhiteSpace(line)) { writer.WriteLine("ERROR Empty command"); continue; } string[] parts = line.Trim().Split(); string command = parts[0].ToUpperInvariant(); string response; switch (command) { case "CAPTURE": response = parts.Length >= 3 ? RunCapture(parts[1], int.Parse(parts[2]), parts.Length > 3 ? parts[3] : "prisoner", writer) : "ERROR Usage: CAPTURE <person_id> <finger_index> [member]"; break; case "VERIFY": response = parts.Length >= 3 ? RunVerify(parts[1], int.Parse(parts[2]), parts.Length > 3 ? parts[3] : "prisoner", writer) : "ERROR Usage: VERIFY <person_id> <finger_index> [member]"; break; case "MATCH": response = RunMatch(writer); break; default: response = "ERROR Unknown command"; break; } if (!string.IsNullOrEmpty(response)) { writer.WriteLine(response); } } catch (Exception ex) { Console.WriteLine("🔥 Bridge error: " + ex.Message); } } }); }
    private string RunCapture(string personId, int fingerIndex, string member, StreamWriter writer) { Invoke((MethodInvoker)(() => { var result = CaptureAndSaveWithResult(personId, fingerIndex, member); writer.WriteLine(result.Message); })); return ""; }
    private string RunVerify(string personId, int fingerIndex, string member, StreamWriter writer) { Invoke((MethodInvoker)(() => { var result = CaptureAndVerifyUsingMatch(personId, fingerIndex, member); writer.WriteLine(result.Message); })); return ""; }
    private string RunMatch(StreamWriter writer) { Invoke((MethodInvoker)(() => { var result = PerformMatch(); writer.WriteLine(result.Message); if (result.Success) { writer.WriteLine($"PERSON_ID:{result.PersonId}"); writer.WriteLine($"FINGER_INDEX:{result.FingerIndex}"); writer.WriteLine($"SCORE:{result.Score:F2}"); } })); return ""; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetDllDirectory(string lpPathName);
    private void UpdateButtonStates() { if (!_isHeadlessMode) { bool isVerificationMode = verificationModeCheckbox.Checked; captureButton.Enabled = !isVerificationMode; captureAndVerifyButton.Enabled = isVerificationMode; matchButton.Enabled = isVerificationMode; } }
    private void DisableControlsUntilConnected() { if (!_isHeadlessMode) { personIdTextBox.Enabled = false; fingerSelector.Enabled = false; verificationModeCheckbox.Enabled = false; captureButton.Enabled = false; captureAndVerifyButton.Enabled = false; matchButton.Enabled = false; } }
    private void EnableControlsAfterConnected() { if (!_isHeadlessMode) { personIdTextBox.Enabled = true; fingerSelector.Enabled = true; verificationModeCheckbox.Enabled = true; UpdateButtonStates(); } }
    private async void ConnectButton_Click(object? sender, EventArgs e) { if (await InitializeDeviceAsync()) { EnableControlsAfterConnected(); connectButton!.Enabled = false; } }
    private async void CaptureButton_Click(object? sender, EventArgs e) { string personId = personIdTextBox.Text.Trim(); if (string.IsNullOrEmpty(personId)) { UpdateStatus("Please enter a Person ID."); return; } int fingerIndex = fingerSelector.SelectedIndex + 1; await CaptureAndSaveWithResult(personId, fingerIndex); }
    private async void CaptureAndVerifyButton_Click(object? sender, EventArgs e) { string personId = personIdTextBox.Text.Trim(); if (string.IsNullOrEmpty(personId)) { UpdateStatus("Please enter a Person ID for verification."); return; } int fingerIndex = fingerSelector.SelectedIndex + 1; await CaptureAndVerifyUsingMatch(personId, fingerIndex); }
    private Dictionary<string, string> LoadConfig(string path) { var config = new Dictionary<string, string>(); if (!File.Exists(path)) throw new FileNotFoundException($"config.sys not found at: {path}"); foreach (var line in File.ReadAllLines(path)) { if (!string.IsNullOrWhiteSpace(line) && line.Contains('=')) { var parts = line.Split('=', 2); config[parts[0].Trim()] = parts[1].Trim(); } } return config; }
    public byte[]? LoadBmpFromDatabase(string personId, int fingerIndex, string member = "prisoner") { try { string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys"); var cfg = LoadConfig(configPath); string connStr = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}"; using var conn = new MySqlConnection(connStr); conn.Open(); string query = "SELECT `image_bmp` FROM `fingerprint_templates` WHERE `image_bmp` IS NOT NULL ORDER BY RAND() LIMIT 1"; using var cmd = new MySqlCommand(query, conn); cmd.Parameters.AddWithValue("@personId", personId);
cmd.Parameters.AddWithValue("@fingerIndex", fingerIndex);
cmd.Parameters.AddWithValue("@member", member);
return (byte[]?)cmd.ExecuteScalar(); } catch (Exception ex) { Console.WriteLine($"❌ Error accessing database: {ex.Message}"); return null; } }
    private void InsertFingerprintToDatabase(string personId, int fingerIndex, byte[] bmpData, byte[]? templateData, string member = "prisoner") { string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys"); var cfg = LoadConfig(configPath); string connectionString = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}"; using var conn = new MySqlConnection(connectionString); conn.Open(); string sql = @"INSERT INTO `fingerprint_templates` (`person_id`, `finger_index`, `image_bmp`, `template`, `member`) VALUES (@person_id, @finger_index, @image_bmp, @template, @member) ON DUPLICATE KEY UPDATE `image_bmp` = VALUES(`image_bmp`), `template` = VALUES(`template`)"; using var cmd = new MySqlCommand(sql, conn); cmd.Parameters.AddWithValue("@personId", personId);
cmd.Parameters.AddWithValue("@fingerIndex", fingerIndex);
cmd.Parameters.AddWithValue("@image_bmp", bmpData);
cmd.Parameters.AddWithValue("@template", templateData ?? (object)DBNull.Value);
cmd.Parameters.AddWithValue("@member", member);
cmd.ExecuteNonQuery(); }
    private string FingerIndexToString(int idx) { return idx switch { 1 => "Right Thumb", 2 => "Right Index", 3 => "Right Middle", 4 => "Right Ring", 5 => "Right Little", 6 => "Left Thumb", 7 => "Left Index", 8 => "Left Middle", 9 => "Left Ring", 10 => "Left Little", _ => "Unknown" }; }
    protected override void OnFormClosing(FormClosingEventArgs e) { trayIcon.Visible = false; trayIcon.Dispose(); _dmaClient?.Dispose(); base.OnFormClosing(e); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (this.WindowState == FormWindowState.Minimized) { this.Hide(); trayIcon.Visible = true; } }
    private void OnTrayOpenClicked(object? sender, EventArgs e) { this.Show(); this.WindowState = FormWindowState.Normal; this.ShowInTaskbar = true; this.BringToFront(); }
    private void OnTrayExitClicked(object? sender, EventArgs e) { trayIcon.Visible = false; Application.Exit(); }
    private void OnTrayAboutClicked(object? sender, EventArgs e) { MessageBox.Show("Fingerprint Bridge Test App v1.0", "About"); }
    private void OnTrayIconDoubleClick(object? sender, EventArgs e) { OnTrayOpenClicked(sender, e); }
    private void VerificationModeCheckbox_CheckedChanged(object? sender, EventArgs e) { UpdateButtonStates(); }
    private async void matchButton_Click(object? sender, EventArgs e) { await PerformMatch(); }
    private List<(string PersonId, int FingerIndex, byte[] Template)> LoadAllNativeFingerprintTemplates()
    {
        var result = new List<(string, int, byte[])>();
        string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys");
        var cfg = LoadConfig(configPath);
        string connStr = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}";
        using var conn = new MySqlConnection(connStr);
        conn.Open();
        string query = "SELECT `person_id`, `finger_index`, `template` FROM `fingerprint_templates` WHERE `template` IS NOT NULL";
        using var cmd = new MySqlCommand(query, conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string personId = reader.GetString("person_id");
            int fingerIndex = reader.GetInt32("finger_index");
            if (reader["template"] != DBNull.Value)
            {
                byte[]? nativeTemplate = (byte[]?)reader["template"];
                if (nativeTemplate != null)
                {
                    result.Add((personId, fingerIndex, nativeTemplate));
                }
            }
        }
        return result;
    }

    private byte[]? LoadNativeTemplateFromDatabase(string personId, int fingerIndex, string member = "prisoner")
    {
        try
        {
            string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.sys");
            var cfg = LoadConfig(configPath);
            string connStr = $"server={cfg["host"]};user={cfg["user"]};password={cfg["password"]};database={cfg["database"]}";
            using var conn = new MySqlConnection(connStr);
            conn.Open();
            string query = "SELECT `template` FROM `fingerprint_templates` WHERE `person_id` = @personId AND `finger_index` = @fingerIndex AND `member` = @member";
            using var cmd = new MySqlCommand(query, conn);
            cmd.Parameters.AddWithValue("@personId", personId);
            cmd.Parameters.AddWithValue("@fingerIndex", fingerIndex);
            cmd.Parameters.AddWithValue("@member", member);
            return (byte[]?)cmd.ExecuteScalar();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Error accessing database: {ex.Message}");
            return null;
        }
    }

    private double GetAdaptiveThreshold(List<dynamic> allMatches, int totalCandidates, string member = "prisoner") { double threshold = 40.0; if (member == "prisoner") threshold += 10; else if (member == "suspect") threshold += 5; if (allMatches.Count > 1) { double bestScore = allMatches[0].Score; double secondBestScore = allMatches[1].Score; double scoreRatio = bestScore / (secondBestScore > 0.1 ? secondBestScore : 0.1); if (scoreRatio > 2.0) threshold -= 5; else if (scoreRatio < 1.5) threshold += 8; } if (totalCandidates > 50) { threshold += Math.Min(10, totalCandidates / 20); } return Math.Max(30, Math.Min(80, threshold)); } 
    public double GetAdaptiveThresholdForVerification(string member) { double threshold = 40.0; if (member == "prisoner") threshold += 10; else if (member == "suspect") threshold += 5; return Math.Max(30, Math.Min(80, threshold)); }
    #endregion
}