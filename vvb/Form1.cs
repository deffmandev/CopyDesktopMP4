using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MediaFoundation; // from MediaFoundation.Net
using MediaFoundation.Misc;
using MediaFoundation.ReadWrite;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.Management;
using System.Text.Json;
using System.Runtime.CompilerServices;

namespace vvb
{
    public partial class Form1 : Form
    {
        // Settings storage
        private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vvb", "settings.json");
        private bool _suspendSettingsSave = false;

        private CancellationTokenSource? _cts;
        private Task? _recordTask;

        // audio capture
        private IWaveIn? _audioCapture; // can be loopback or capture
        private int _audioStreamIndex = -1;
        private long _audioRtStart = 0;

        // audio queue/writer
        private ConcurrentQueue<(byte[] Data, long Timestamp)> _audioQueue = new ConcurrentQueue<(byte[] Data, long Timestamp)>();
        private AutoResetEvent _audioEvent = new AutoResetEvent(false);
        private Task? _audioWriterTask;
        private volatile bool _audioWriterRunning = false;
        private int _audioBytesPerSecond = 44100 * 2 * 2; // default PCM16 bytes/sec (sampleRate * channels * bytesPerSample)
        private Stopwatch? _recordingStopwatch;

        // performance
        private PerformanceCounter? _cpuCounter;
        private PerformanceCounter? _ramCounter;
        private System.Windows.Forms.Timer? _uiTimer;
        private List<PerformanceCounter> _gpuCounters = new List<PerformanceCounter>();
        private Dictionary<int, List<PerformanceCounter>> _gpuCountersByAdapter = new Dictionary<int, List<PerformanceCounter>>();
        private bool _gpuPerformanceCountersAvailable = false;

        // tracking
         private string _currentFile = "";
         private int _framesCount = 0;
         private Stopwatch _fpsSw = new Stopwatch();
         private float _lastAudioLevel = 0f;

        // sink writers for double-buffer rotation
        private class SinkInfo
        {
            public IMFSinkWriter? Writer;
            public int VideoStreamIndex = -1;
            public int AudioStreamIndex = -1;
            public IMFMediaType? OutVideoType;
            public IMFMediaType? InVideoType;
            public IMFMediaType? OutAudioType;
            public IMFMediaType? InAudioType;
            public string? FilePath;
            // store timestamp (100ns units) and cursor position (screen coordinates)
            public List<(long Timestamp, int X, int Y)> CursorPositions = new List<(long, int, int)>();
        }
        private SinkInfo _sinkA = new SinkInfo();
        private SinkInfo _sinkB = new SinkInfo();
        private volatile int _activeSink = 0; // 0 => A, 1 => B
        private readonly object _sinkLock = new object();

        // P/Invoke structures and function to get cursor info
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINTAPI { public int x; public int y; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINTAPI ptScreenPos;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool GetCursorInfo(out CURSORINFO pci);

        private const int CURSOR_SHOWING = 0x00000001;

        // Draw cursor helpers
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DrawIcon(IntPtr hDC, int X, int Y, IntPtr hIcon);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        public Form1()
        {
            InitializeComponent();

            // Fill GPU list (use Win32_VideoController)
            try
            {
                var searcher = new ManagementObjectSearcher("select DeviceID, Name from Win32_VideoController");
                foreach (var obj in searcher.Get())
                {
                    var name = obj["Name"]?.ToString() ?? "Unknown";
                    var id = obj["DeviceID"]?.ToString() ?? name;
                    comboGpu.Items.Add(new ComboboxItem { Text = name, Value = id });
                }
                if (comboGpu.Items.Count > 0) comboGpu.SelectedIndex = 0;
            }
            catch { comboGpu.Items.Add(new ComboboxItem { Text = "Default", Value = "" }); comboGpu.SelectedIndex = 0; }

            // Try to initialize GPU Engine performance counters (Windows 10+)
            try
            {
                if (PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    var instances = cat.GetInstanceNames();
                    // GPU Engine instances enumerated
                    var rxLuid = new System.Text.RegularExpressions.Regex("luid[_-]?(\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    var rxAdapter = new System.Text.RegularExpressions.Regex("adapter[_-]?(\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    foreach (var inst in instances)
                    {
                        try
                        {
                            bool hasGpuUsage = false;
                            try
                            {
                                var counters = cat.GetCounters(inst);
                                foreach (var c in counters)
                                {
                                    if (string.Equals(c.CounterName, "% GPU Usage", StringComparison.OrdinalIgnoreCase))
                                    {
                                        hasGpuUsage = true;
                                        break;
                                    }
                                }
                            }
                            catch (Exception exCounters)
                            {
                                // ignore counter enumeration errors
                            }

                            if (!hasGpuUsage)
                            {
                                continue;
                            }

                            var pc = new PerformanceCounter("GPU Engine", "% GPU Usage", inst, true);
                            _ = pc.NextValue();

                            // try to determine adapter index from instance name (luid_N or adapterN)
                            int adapter = 0;
                            var m = rxLuid.Match(inst);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out var ai)) adapter = ai;
                            else if ((m = rxAdapter.Match(inst)).Success && int.TryParse(m.Groups[1].Value, out ai)) adapter = ai;

                            if (!_gpuCountersByAdapter.TryGetValue(adapter, out var list))
                            {
                                list = new List<PerformanceCounter>();
                                _gpuCountersByAdapter[adapter] = list;
                            }
                            list.Add(pc);
                        }
                        catch (Exception ex) { /* ignore create counter errors */ }
                    }
                    // flatten to _gpuCounters for backward compat if needed
                    _gpuCounters.Clear();
                    foreach (var kv in _gpuCountersByAdapter) _gpuCounters.AddRange(kv.Value);
                    _gpuPerformanceCountersAvailable = _gpuCounters.Count > 0;
                }
                else { _gpuPerformanceCountersAvailable = false; }
            }
            catch (Exception) { _gpuPerformanceCountersAvailable = false; }

            // encoder options
            comboEncoder.Items.Add(new ComboboxItem { Text = "Hardware (si disponible)", Value = "hw" });
            comboEncoder.Items.Add(new ComboboxItem { Text = "Software", Value = "sw" });
            comboEncoder.SelectedIndex = 0;

            // audio sources: list loopback (render) devices and capture devices
            try
            {
                var mm = new MMDeviceEnumerator();
                var renderDevices = mm.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                var names = new List<string>();
                foreach (var dev in renderDevices)
                {
                    names.Add(dev.FriendlyName);
                    comboAudio.Items.Add(new ComboboxItem { Text = "Loopback: " + dev.FriendlyName, Value = "mm:" + dev.ID });
                }
                // also list capture devices
                comboAudio.Items.Add(new ComboboxItem { Text = "--- Inputs ---", Value = "sep" });
                for (int i = 0; i < WaveInEvent.DeviceCount; i++)
                {
                    var caps = WaveInEvent.GetCapabilities(i);
                    comboAudio.Items.Add(new ComboboxItem { Text = "Input: " + caps.ProductName, Value = "in:" + i });
                }
                if (comboAudio.Items.Count > 0) comboAudio.SelectedIndex = 0;

                // audio render devices enumerated
            }
            catch (Exception)
            {
                // ignore audio enumeration errors
                comboAudio.Items.Add(new ComboboxItem { Text = "Loopback (default)", Value = "loopback" });
                for (int i = 0; i < WaveInEvent.DeviceCount; i++)
                {
                    var caps = WaveInEvent.GetCapabilities(i);
                    comboAudio.Items.Add(new ComboboxItem { Text = "Input: " + caps.ProductName, Value = "in:" + i });
                }
                comboAudio.SelectedIndex = 0;
            }

            // bitrate choices
            comboBitrate.Items.Add(new ComboboxItem { Text = "2000", Value = 2000000 });
            comboBitrate.Items.Add(new ComboboxItem { Text = "4000", Value = 4000000 });
            comboBitrate.Items.Add(new ComboboxItem { Text = "8000", Value = 8000000 });
            comboBitrate.SelectedIndex = 2;

            // fps choices
            comboFps.Items.Add(new ComboboxItem { Text = "15", Value = 15 });
            comboFps.Items.Add(new ComboboxItem { Text = "24", Value = 24 });
            comboFps.Items.Add(new ComboboxItem { Text = "30", Value = 30 });
            comboFps.Items.Add(new ComboboxItem { Text = "60", Value = 60 });
            comboFps.SelectedIndex = 0;

            // Load settings (will apply saved selections if present)
            LoadSettings();

            // Attach change handlers to save settings when user modifies options
            comboGpu.SelectedIndexChanged += OnSettingChanged;
            comboEncoder.SelectedIndexChanged += OnSettingChanged;
            comboAudio.SelectedIndexChanged += OnSettingChanged;
            comboBitrate.SelectedIndexChanged += OnSettingChanged;
            comboFps.SelectedIndexChanged += OnSettingChanged;

            try
            {
                _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _ramCounter = new PerformanceCounter("Memory", "Available MBytes");
            }
            catch { }

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 500; // update UI twice per second
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();
        }

        private void UiTimer_Tick(object? sender, EventArgs e)
        {
            try
            {
                if (_cpuCounter != null)
                {
                    float cpu = _cpuCounter.NextValue();
                    cpuLabel.Text = $"CPU: {cpu:F1}%";
                }
                if (_ramCounter != null)
                {
                    float ramMb = _ramCounter.NextValue();
                    ramLabel.Text = $"RAM libre: {ramMb:F0} MB";
                }

                // GPU info: prefer PerformanceCounter 'GPU Engine' if available
                try
                {
                    if (_gpuPerformanceCountersAvailable)
                    {
                        // compute per-adapter max load
                        foreach (var kv in _gpuCountersByAdapter)
                        {
                            int adapter = kv.Key;
                            float maxLoad = 0f;
                            foreach (var pc in kv.Value)
                            {
                                try { var v = pc.NextValue(); if (v > maxLoad) maxLoad = v; } catch { }
                            }
                            if (adapter == 0)
                                gpuLabel.Text = $"GPU charge: {maxLoad:F1}%";
                            else if (adapter == 1)
                                gpu2Label.Text = $"GPU2 charge: {maxLoad:F1}%";
                            else
                            {
                                // for adapters >1, optionally log or ignore
                            }
                        }
                    }
                    else
                    {
                         // fallback to WMI approach
                         int load = 0;
                         try
                         {
                             var searcher2 = new ManagementObjectSearcher("select LoadPercentage from Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
                             foreach (var obj in searcher2.Get())
                             {
                                 try { var lp = obj["LoadPercentage"]; if (lp != null) load = Math.Max(load, Convert.ToInt32(lp)); } catch { }
                             }
                         }
                         catch { }

                        gpuLabel.Text = load > 0 ? $"GPU charge: {load}% (WMI)" : "GPU: N/A (compteurs perf indisponibles)";
                     }
                 }
                 catch { gpuLabel.Text = "GPU: N/A"; }

                // file size
                if (!string.IsNullOrEmpty(_currentFile) && File.Exists(_currentFile))
                {
                    var fi = new FileInfo(_currentFile);
                    fileSizeLabel.Text = $"Fichier vidéo: {fi.Length / 1024 / 1024} MB";
                }
                else
                {
                    fileSizeLabel.Text = "Fichier vidéo: N/A";
                }

                // fps
                if (_fpsSw.IsRunning)
                {
                    double elapsed = _fpsSw.Elapsed.TotalSeconds;
                    double fps = elapsed > 0 ? _framesCount / elapsed : 0;
                    realFpsLabel.Text = $"FPS réel: {fps:F1}";
                }
                else
                {
                    realFpsLabel.Text = "FPS réel: N/A";
                }

                audioLevelLabel.Text = $"Niveau audio: {_lastAudioLevel:F2}";
            }
            catch (Exception) { }
        }

        private void startButton_Click(object sender, EventArgs e)
        {
            Directory.CreateDirectory("C:\\Videos");
            startButton.Enabled = false;
            stopButton.Enabled = true;
            statusLabel.Text = "Statut : enregistrement...";

            _cts = new CancellationTokenSource();
            _recordTask = Task.Run(() => RecordLoop(_cts.Token));
        }

        private void stopButton_Click(object sender, EventArgs e)
        {
            stopButton.Enabled = false;
            _cts?.Cancel();
            statusLabel.Text = "Statut : arrêt en cours...";

            _recordTask?.ContinueWith(t =>
            {
                this.Invoke(new Action(() =>
                {
                    startButton.Enabled = true;
                    statusLabel.Text = "Statut : inactif";
                }));
            });
        }

        private ComboboxItem? GetSelected(ComboBox cb)
        {
            return cb.SelectedItem as ComboboxItem;
        }

        private void SetupAudioCapture(string selection)
        {
            // stop existing
            try
            {
                if (_audioCapture is WaveInEvent w)
                {
                    w.DataAvailable -= Audio_DataAvailable;
                    w.StopRecording();
                    w.Dispose();
                }
                else if (_audioCapture is WasapiLoopbackCapture wb)
                {
                    wb.DataAvailable -= Audio_DataAvailable;
                    wb.StopRecording();
                    wb.Dispose();
                }
                _audioCapture = null;
            }
            catch (Exception) { }

            if (selection.StartsWith("in:"))
            {
                int idx = int.Parse(selection.Substring(3));
                var wi = new WaveInEvent();
                wi.DeviceNumber = idx;
                // request 16-bit, 44100 Hz stereo for input devices
                wi.WaveFormat = new WaveFormat(44100, 16, 2);
                wi.DataAvailable += Audio_DataAvailable;
                _audioCapture = wi;
            }
            else if (selection.StartsWith("mm:"))
            {
                var id = selection.Substring(3);
                try
                {
                    var mm = new MMDeviceEnumerator();
                    var dev = mm.GetDevice(id);
                    var wb = new WasapiLoopbackCapture(dev);
                    // do NOT force WaveFormat; use device default
                    wb.DataAvailable += Audio_DataAvailable;
                    _audioCapture = wb;
                }
                catch (Exception ex)
                {
                    var wb = new WasapiLoopbackCapture();
                    wb.DataAvailable += Audio_DataAvailable;
                    _audioCapture = wb;
                }
            }
            else
            {
                // default loopback on default device
                var wb = new WasapiLoopbackCapture();
                wb.DataAvailable += Audio_DataAvailable;
                _audioCapture = wb;
            }

            // log selected capture format if available
            try
            {
                if (_audioCapture is WaveInEvent win)
                {
                    var _ = win.WaveFormat;
                }
                else if (_audioCapture is WasapiLoopbackCapture wbl)
                {
                    var __ = wbl.WaveFormat;
                }
            }
            catch { }
        }

        private void Audio_DataAvailable(object? sender, WaveInEventArgs a)
        {
            try
            {
                int bytes = a.BytesRecorded;
                if (bytes <= 0) return;

                WaveFormat waveFmt;
                if (sender is WasapiLoopbackCapture wbl)
                {
                    waveFmt = wbl.WaveFormat;
                }
                else if (sender is WaveInEvent win)
                {
                    waveFmt = win.WaveFormat;
                }
                else
                {
                    waveFmt = new WaveFormat(44100, 16, 2);
                }

                // compute simple level and convert to PCM16 (little-endian)
                float level = 0f;
                byte[] bufferBytes;

                if (waveFmt.Encoding == WaveFormatEncoding.IeeeFloat && waveFmt.BitsPerSample == 32)
                {
                    int samples = bytes / 4;
                    bufferBytes = new byte[samples * 2];
                    for (int i = 0; i < samples; i++)
                    {
                        float val = BitConverter.ToSingle(a.Buffer, i * 4);
                        level = Math.Max(level, Math.Abs(val));
                        int int16 = (int)(val * short.MaxValue);
                        if (int16 > short.MaxValue) int16 = short.MaxValue;
                        if (int16 < short.MinValue) int16 = short.MinValue;
                        var b = BitConverter.GetBytes((short)int16);
                        bufferBytes[i * 2] = b[0];
                        bufferBytes[i * 2 + 1] = b[1];
                    }
                }
                else if (waveFmt.BitsPerSample == 16)
                {
                    bufferBytes = new byte[bytes];
                    Array.Copy(a.Buffer, bufferBytes, bytes);
                    for (int i = 0; i + 1 < bytes; i += 2)
                    {
                        short s16 = BitConverter.ToInt16(bufferBytes, i);
                        level = Math.Max(level, Math.Abs(s16) / (float)short.MaxValue);
                    }
                }
                else if (waveFmt.BitsPerSample == 8)
                {
                    // convert unsigned 8-bit PCM to signed 16-bit
                    int samples = bytes;
                    bufferBytes = new byte[samples * 2];
                    for (int i = 0; i < samples; i++)
                    {
                        int u8 = a.Buffer[i];
                        short s16 = (short)((u8 - 128) << 8);
                        var b = BitConverter.GetBytes(s16);
                        bufferBytes[i * 2] = b[0];
                        bufferBytes[i * 2 + 1] = b[1];
                        level = Math.Max(level, Math.Abs((u8 - 128) / 128f));
                    }
                }
                else
                {
                    bufferBytes = new byte[bytes];
                    Array.Copy(a.Buffer, bufferBytes, bytes);
                }

                _lastAudioLevel = level;
                long ts = 0;
                try { if (_recordingStopwatch != null) ts = (long)(_recordingStopwatch.Elapsed.TotalSeconds * 10000000.0); } catch { ts = 0; }
                _audioQueue.Enqueue((bufferBytes, ts));
                _audioEvent.Set();
            }
            catch (Exception) { }
        }

        private void RecordLoop(CancellationToken token)
        {
            // Initialize Media Foundation
            MFExtern.MFStartup(0x00020070, MFStartup.Full);

            try
            {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var outputFile = $"C:\\Videos\\capture_{timestamp}.mp4";
                _currentFile = outputFile;

                int width = Screen.PrimaryScreen.Bounds.Width;
                int height = Screen.PrimaryScreen.Bounds.Height;
                var fpsItem = GetSelected(comboFps);
                int fps = fpsItem != null ? (int)fpsItem.Value : 15;

                // pick encoder mode
                var enc = GetSelected(comboEncoder)?.Value as string ?? "hw";
                var bitrateItem = GetSelected(comboBitrate);
                int bitrate = bitrateItem != null ? (int)bitrateItem.Value : 8000000;

                IMFSinkWriter? sinkWriter = null;
                int videoStreamIndex = -1;
                int audioStreamIndexLocal = -1;

                IMFMediaType? outMediaType = null, inMediaType = null, outAudioType = null, inAudioType = null;

                void ReleaseSinkResources()
                {
                    try { if (sinkWriter != null) { sinkWriter.Finalize_(); Marshal.ReleaseComObject(sinkWriter); sinkWriter = null; } } catch { }
                    try { if (outMediaType != null) { Marshal.ReleaseComObject(outMediaType); outMediaType = null; } } catch { }
                    try { if (inMediaType != null) { Marshal.ReleaseComObject(inMediaType); inMediaType = null; } } catch { }
                    try { if (outAudioType != null) { Marshal.ReleaseComObject(outAudioType); outAudioType = null; } } catch { }
                    try { if (inAudioType != null) { Marshal.ReleaseComObject(inAudioType); inAudioType = null; } } catch { }
                }

                Action<string> CreateSinkForFile = (outputFile) =>
                {
                    ReleaseSinkResources();
                    // Configure output media type (H.264)
                    MFExtern.MFCreateMediaType(out outMediaType);
                    outMediaType.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video);
                    outMediaType.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.H264);
                    outMediaType.SetUINT32(MFAttributesClsid.MF_MT_AVG_BITRATE, bitrate);
                    outMediaType.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2);
                    long frameSizeLocal = ((long)width << 32) | (long)height;
                    outMediaType.SetUINT64(MFAttributesClsid.MF_MT_FRAME_SIZE, frameSizeLocal);
                    long frameRateLocal = ((long)fps << 32) | 1L;
                    outMediaType.SetUINT64(MFAttributesClsid.MF_MT_FRAME_RATE, frameRateLocal);
                    long pixelAspectLocal = ((long)1 << 32) | 1L;
                    outMediaType.SetUINT64(MFAttributesClsid.MF_MT_PIXEL_ASPECT_RATIO, pixelAspectLocal);

                    IMFAttributes? attributes2 = null;
                    if (enc == "hw") MFExtern.MFCreateAttributes(out attributes2, 1);

                    // This helper is no longer used directly; creation is handled in CreateSink for specific SinkInfo
                };
                // New CreateSink that initializes a SinkInfo with video+audio types
                Action<SinkInfo,string,int,int> CreateSink = (sinkInfo, outFile, sampleRate, channels) =>
                {
                    // release any existing sink in sinkInfo
                    try { if (sinkInfo.Writer != null) { sinkInfo.Writer.Finalize_(); Marshal.ReleaseComObject(sinkInfo.Writer); sinkInfo.Writer = null; } } catch { }
                    try { if (sinkInfo.OutVideoType != null) { Marshal.ReleaseComObject(sinkInfo.OutVideoType); sinkInfo.OutVideoType = null; } } catch { }
                    try { if (sinkInfo.InVideoType != null) { Marshal.ReleaseComObject(sinkInfo.InVideoType); sinkInfo.InVideoType = null; } } catch { }
                    try { if (sinkInfo.OutAudioType != null) { Marshal.ReleaseComObject(sinkInfo.OutAudioType); sinkInfo.OutAudioType = null; } } catch { }
                    try { if (sinkInfo.InAudioType != null) { Marshal.ReleaseComObject(sinkInfo.InAudioType); sinkInfo.InAudioType = null; } } catch { }

                    IMFAttributes? attributes2 = null;
                    if (enc == "hw") MFExtern.MFCreateAttributes(out attributes2, 1);

                    // create writer
                    IMFSinkWriter writerLocal;
                    MFExtern.MFCreateSinkWriterFromURL(outFile, null, attributes2, out writerLocal);

                    // video out type
                    IMFMediaType outV; MFExtern.MFCreateMediaType(out outV);
                    outV.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video);
                    outV.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.H264);
                    outV.SetUINT32(MFAttributesClsid.MF_MT_AVG_BITRATE, bitrate);
                    outV.SetUINT32(MFAttributesClsid.MF_MT_INTERLACE_MODE, 2);
                    long frameSizeLocal = ((long)width << 32) | (long)height;
                    outV.SetUINT64(MFAttributesClsid.MF_MT_FRAME_SIZE, frameSizeLocal);
                    long frameRateLocal = ((long)fps << 32) | 1L;
                    outV.SetUINT64(MFAttributesClsid.MF_MT_FRAME_RATE, frameRateLocal);
                    outV.SetUINT64(MFAttributesClsid.MF_MT_PIXEL_ASPECT_RATIO, ((long)1 << 32) | 1L);

                    int videoIndex; writerLocal.AddStream(outV, out videoIndex);

                    IMFMediaType inV; MFExtern.MFCreateMediaType(out inV);
                    inV.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Video);
                    inV.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.RGB32);
                    inV.SetUINT64(MFAttributesClsid.MF_MT_FRAME_SIZE, frameSizeLocal);
                    inV.SetUINT64(MFAttributesClsid.MF_MT_FRAME_RATE, frameRateLocal);
                    writerLocal.SetInputMediaType(videoIndex, inV, null);

                    // audio out/in types
                    IMFMediaType outA; MFExtern.MFCreateMediaType(out outA);
                    outA.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Audio);
                    outA.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.AAC);
                    outA.SetUINT32(MFAttributesClsid.MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate);
                    outA.SetUINT32(MFAttributesClsid.MF_MT_AUDIO_NUM_CHANNELS, channels);
                    int audioIndex; writerLocal.AddStream(outA, out audioIndex);

                    IMFMediaType inA; MFExtern.MFCreateMediaType(out inA);
                    inA.SetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, MFMediaType.Audio);
                    inA.SetGUID(MFAttributesClsid.MF_MT_SUBTYPE, MFMediaType.PCM);
                    inA.SetUINT32(MFAttributesClsid.MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                    inA.SetUINT32(MFAttributesClsid.MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate);
                    inA.SetUINT32(MFAttributesClsid.MF_MT_AUDIO_NUM_CHANNELS, channels);
                    writerLocal.SetInputMediaType(audioIndex, inA, null);

                    writerLocal.BeginWriting();

                    sinkInfo.Writer = writerLocal;
                    sinkInfo.VideoStreamIndex = videoIndex;
                    sinkInfo.AudioStreamIndex = audioIndex;
                    sinkInfo.OutVideoType = outV;
                    sinkInfo.InVideoType = inV;
                    sinkInfo.OutAudioType = outA;
                    sinkInfo.InAudioType = inA;
                };

                // Prepare audio capture first so we know sampleRate/channels for sinks
                var audioSel = GetSelected(comboAudio)?.Value as string ?? "loopback";
                SetupAudioCapture(audioSel);
                int sampleRate = 44100;
                int channels = 2;
                try { if (_audioCapture != null) { sampleRate = _audioCapture.WaveFormat.SampleRate; channels = _audioCapture.WaveFormat.Channels; } } catch { }
                _audioBytesPerSecond = sampleRate * channels * 2;

                // Create initial sinks (double-writer)
                var tsNameA = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var fileA = $"C:\\Videos\\capture_{tsNameA}.mp4";

                CreateSink(_sinkA, fileA, sampleRate, channels);

                // active sink = A (sinkB will be created on demand)
                _activeSink = 0;
                _currentFile = fileA;

                 long rtDuration = 10000000 / fps; // 100-ns units

                 // Start a shared stopwatch to timestamp audio and video samples for sync
                 _recordingStopwatch = new Stopwatch();
                 _recordingStopwatch.Start();

                 // start audio writer thread (it will use active sink dynamically)
                 _audioQueue = new ConcurrentQueue<(byte[] Data, long Timestamp)>();
                 _audioEvent = new AutoResetEvent(false);
                 _audioWriterRunning = true;
                 _audioRtStart = 0;
                 _audioWriterTask = Task.Run(() => AudioWriterLoop(_cts!.Token));

                 _audioCapture!.StartRecording();

                 var bmp = new Bitmap(width, height, PixelFormat.Format32bppRgb);
                 var g = Graphics.FromImage(bmp);

                 var rect = new Rectangle(0, 0, width, height);

                 _framesCount = 0;
                 _fpsSw.Restart();

                 const long maxFileBytes = 1L * 1024L * 1024L * 1024L; // 1 GB

                while (!token.IsCancellationRequested)
                {
                    var loopStart = Stopwatch.GetTimestamp();

                    g.CopyFromScreen(0, 0, 0, 0, new Size(width, height));

                    // timestamp for this frame
                    long sampleTime = _recordingStopwatch != null ? (long)(_recordingStopwatch.Elapsed.TotalSeconds * 10000000.0) : _audioRtStart;

                    // draw mouse cursor if visible and record position
                    try
                    {
                        CURSORINFO ci;
                        ci.cbSize = Marshal.SizeOf<CURSORINFO>();
                        if (GetCursorInfo(out ci) && (ci.flags & CURSOR_SHOWING) != 0)
                        {
                            int cx = ci.ptScreenPos.x;
                            int cy = ci.ptScreenPos.y;
                            // store position with timestamp
                            lock (_sinkLock)
                            {
                                var s = _activeSink == 0 ? _sinkA : _sinkB;
                                s.CursorPositions.Add((sampleTime, cx, cy));
                            }

                            // draw onto current frame
                            try
                            {
                                ICONINFO ii;
                                if (GetIconInfo(ci.hCursor, out ii))
                                {
                                    int hx = ii.xHotspot;
                                    int hy = ii.yHotspot;
                                    IntPtr hdc = g.GetHdc();
                                    try { DrawIcon(hdc, cx - hx, cy - hy, ci.hCursor); }
                                    finally { g.ReleaseHdc(hdc); }
                                    try { if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask); } catch { }
                                    try { if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor); } catch { }
                                }
                            }
                            catch { }
                        }
                    }
                    catch { }

                    var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        // Create sample
                        IMFSample sample;
                        MFExtern.MFCreateSample(out sample);

                        IMFMediaBuffer buffer;
                        int bytes = Math.Abs(data.Stride) * height;
                        MFExtern.MFCreateMemoryBuffer(bytes, out buffer);

                        IntPtr pBuffer = IntPtr.Zero;
                        int maxLen, currentLen;
                        buffer.Lock(out pBuffer, out maxLen, out currentLen);
                        try
                        {
                            int rowBytes = Math.Abs(data.Stride);
                            byte[] row = new byte[rowBytes];
                            for (int y = 0; y < height; y++)
                            {
                                int srcRow = data.Stride > 0 ? (height - 1 - y) : y;
                                IntPtr srcPtr = IntPtr.Add(data.Scan0, srcRow * data.Stride);
                                IntPtr dstPtr = IntPtr.Add(pBuffer, y * rowBytes);

                                Marshal.Copy(srcPtr, row, 0, rowBytes);
                                Marshal.Copy(row, 0, dstPtr, rowBytes);
                            }
                        }
                        finally { buffer.Unlock(); }

                        buffer.SetCurrentLength(bytes);
                        sample.AddBuffer(buffer);

                         sample.SetSampleTime(sampleTime);
                         sample.SetSampleDuration(rtDuration);

                        // write video sample to active sink
                        SinkInfo active;
                        lock (_sinkLock) { active = _activeSink == 0 ? _sinkA : _sinkB; }
                       try
                       {
                           active.Writer?.WriteSample(active.VideoStreamIndex, sample);
                       }
                       catch (Exception) { }

                        Marshal.ReleaseComObject(buffer);
                        Marshal.ReleaseComObject(sample);

                        // no manual rtStart increment; timestamps come from stopwatch
                    }
                    finally { bmp.UnlockBits(data); }

                    _framesCount++;

                    // rotation check
                    try
                    {
                        if (!string.IsNullOrEmpty(_currentFile) && File.Exists(_currentFile))
                        {
                            var fi = new FileInfo(_currentFile);
                            if (fi.Length >= maxFileBytes)
                            {
                                // rotation triggered

                                int prevActive;
                                lock (_sinkLock) { prevActive = _activeSink; }
                                int inactive = prevActive == 0 ? 1 : 0;
                                var sinkToPrepare = inactive == 0 ? _sinkA : _sinkB;
                                var tsName = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                                var newFile = $"C:\\Videos\\capture_{tsName}.mp4";

                                try { CreateSink(sinkToPrepare, newFile, sampleRate, channels); }
                                catch (Exception) { }

                                // switch active sink
                                lock (_sinkLock)
                                {
                                    _activeSink = inactive;
                                    _currentFile = newFile;
                                }

                                // restart timestamps
                                _recordingStopwatch = new Stopwatch(); _recordingStopwatch.Start(); _audioRtStart = 0;

                                // finalize previous sink in background
                                var oldSink = prevActive == 0 ? _sinkA : _sinkB;
                                Task.Run(() =>
                                {
                                    try
                                    {
                                        Thread.Sleep(200);
                                        if (oldSink.Writer != null)
                                        {
                                            oldSink.Writer.Finalize_();
                                            Marshal.ReleaseComObject(oldSink.Writer);
                                            oldSink.Writer = null;
                                        }
                                        try { if (oldSink.OutVideoType != null) { Marshal.ReleaseComObject(oldSink.OutVideoType); oldSink.OutVideoType = null; } } catch { }
                                        try { if (oldSink.InVideoType != null) { Marshal.ReleaseComObject(oldSink.InVideoType); oldSink.InVideoType = null; } } catch { }
                                        try { if (oldSink.OutAudioType != null) { Marshal.ReleaseComObject(oldSink.OutAudioType); oldSink.OutAudioType = null; } } catch { }
                                        try { if (oldSink.InAudioType != null) { Marshal.ReleaseComObject(oldSink.InAudioType); oldSink.InAudioType = null; } } catch { }
                                    }
                                    catch (Exception) { /* ignore finalize errors */ }
                                });
                            }
                        }
                    }
                    catch (Exception) { }

                    var loopEnd = Stopwatch.GetTimestamp();
                    double loopMs = (loopEnd - loopStart) * 1000.0 / Stopwatch.Frequency;
                    double targetMs = 1000.0 / fps;
                    int sleep = (int)Math.Max(0, targetMs - loopMs);
                    if (sleep > 0) Thread.Sleep(sleep);
                }

                 // stop audio capture and writer
                 try
                 {
                     _audioCapture?.StopRecording();
                 }
                 catch (Exception) { }

                 _audioWriterRunning = false;
                 _audioEvent.Set();
                 _audioWriterTask?.Wait(2000);

                 try
                 {
                    _audioCapture?.Dispose();
                    _audioCapture = null;
                 }
                 catch (Exception) { }

                 g.Dispose();
                 bmp.Dispose();

                // finalize both sinks
                try
                {
                    if (_sinkA.Writer != null) { _sinkA.Writer.Finalize_(); Marshal.ReleaseComObject(_sinkA.Writer); _sinkA.Writer = null; }
                }
                catch { }
                try
                {
                    if (_sinkB.Writer != null) { _sinkB.Writer.Finalize_(); Marshal.ReleaseComObject(_sinkB.Writer); _sinkB.Writer = null; }
                }
                catch { }

            }
            catch (Exception ex)
            {
                this.Invoke(new Action(() => MessageBox.Show("Erreur: " + ex.Message)));
            }
            finally
            {
                MFExtern.MFShutdown();
            }
        }

        private void AudioWriterLoop(CancellationToken token)
        {
            try
            {
                while (_audioWriterRunning || !_audioQueue.IsEmpty)
                {
                    if (!_audioQueue.TryDequeue(out var data))
                    {
                        _audioEvent.WaitOne(200);
                        continue;
                    }

                    try
                    {
                        IMFSample sample;
                        MFExtern.MFCreateSample(out sample);
                        IMFMediaBuffer mediaBuffer;
                        MFExtern.MFCreateMemoryBuffer(data.Data.Length, out mediaBuffer);

                        IntPtr pBuffer;
                        int maxLen, curLen;
                        mediaBuffer.Lock(out pBuffer, out maxLen, out curLen);
                        Marshal.Copy(data.Data, 0, pBuffer, data.Data.Length);
                        mediaBuffer.Unlock();

                        mediaBuffer.SetCurrentLength(data.Data.Length);
                        sample.AddBuffer(mediaBuffer);

                        // compute timestamps using _audioRtStart
                        int bytesPerSec = _audioBytesPerSecond;
                        long duration = (long)((double)data.Data.Length / bytesPerSec * 10000000.0);

                        long sampleTime = data.Timestamp != 0 ? data.Timestamp : _audioRtStart;
                        sample.SetSampleTime(sampleTime);
                        sample.SetSampleDuration(duration);

                        // write to active sink
                        SinkInfo active;
                        lock (_sinkLock) { active = _activeSink == 0 ? _sinkA : _sinkB; }
                        try
                        {
                            if (active.Writer != null)
                            {
                                active.Writer.WriteSample(active.AudioStreamIndex, sample);
                            }
                            else { }

                        }
                        catch (Exception) { }

                        _audioRtStart = sampleTime + duration;

                        Marshal.ReleaseComObject(mediaBuffer);
                        Marshal.ReleaseComObject(sample);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private void OnSettingChanged(object? sender, EventArgs e)
        {
            if (_suspendSettingsSave) return;
            SaveSettings();
        }

        private class AppSettings
        {
            public int SelectedGpu { get; set; } = -1;
            public int SelectedEncoder { get; set; } = 0;
            public int SelectedAudio { get; set; } = 0;
            public int SelectedBitrate { get; set; } = 2;
            public int SelectedFps { get; set; } = 0;
        }

        private void LoadSettings()
        {
            try
            {
                var dir = Path.GetDirectoryName(_settingsPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir!);
                if (!File.Exists(_settingsPath)) return;

                var json = File.ReadAllText(_settingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings == null) return;

                _suspendSettingsSave = true;
                if (settings.SelectedGpu >= 0 && settings.SelectedGpu < comboGpu.Items.Count) comboGpu.SelectedIndex = settings.SelectedGpu;
                if (settings.SelectedEncoder >= 0 && settings.SelectedEncoder < comboEncoder.Items.Count) comboEncoder.SelectedIndex = settings.SelectedEncoder;
                if (settings.SelectedAudio >= 0 && settings.SelectedAudio < comboAudio.Items.Count) comboAudio.SelectedIndex = settings.SelectedAudio;
                if (settings.SelectedBitrate >= 0 && settings.SelectedBitrate < comboBitrate.Items.Count) comboBitrate.SelectedIndex = settings.SelectedBitrate;
                if (settings.SelectedFps >= 0 && settings.SelectedFps < comboFps.Items.Count) comboFps.SelectedIndex = settings.SelectedFps;
                _suspendSettingsSave = false;
            }
            catch (Exception) { }
        }

        private void SaveSettings()
        {
            try
            {
                var settings = new AppSettings
                {
                    SelectedGpu = comboGpu.SelectedIndex,
                    SelectedEncoder = comboEncoder.SelectedIndex,
                    SelectedAudio = comboAudio.SelectedIndex,
                    SelectedBitrate = comboBitrate.SelectedIndex,
                    SelectedFps = comboFps.SelectedIndex
                };

                var dir = Path.GetDirectoryName(_settingsPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir!);
                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_settingsPath, json);
            }
            catch (Exception) { }
        }
    }

    // simple class to support combobox visual selection & value storage
    public class ComboboxItem
    {
        public string Text { get; set; } = "";
        public object Value { get; set; } = "";
        public override string ToString() { return Text; }
    }
}
