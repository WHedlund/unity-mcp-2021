using System;
using System.Collections;
using System.Collections.Generic;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using System.Threading.Tasks;
using System.Threading;
using UnityEngine;

public class McpServer : MonoBehaviour
{
    [Header("Text-to-Speech Server")]
    public string EndpointURL = "http://127.0.0.1:8002/speech-service/mcp";
    public AudioSource audioSource;

    private HttpClientTransport clientTransport;
    private McpClient client;
    private bool isConnected = false;

    // ===== New: queue state =====
    private readonly Queue<(string text, string sender)> _ttsQueue = new Queue<(string, string)>();
    private bool _queueWorkerRunning = false;
    private bool _interruptCurrent = false;

    // Optional: expose this to switch behavior at runtime.
    [Tooltip("If true, new items clear queue and interrupt current playback.")]
    public bool InterruptOnNewRequest = false;

    public class TtsResult
    {
        public bool Success;
        public string Error;
        public byte[] AudioBytes;
        public string Mime;
        public AudioType AudioType;
        public string Extension;
    }

    private async void Start()
    {
        await ConnectAsync();
    }

    private async Task ConnectAsync()
    {
        try
        {
            Debug.Log($"Connecting to MCP endpoint: {EndpointURL}");

            clientTransport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(EndpointURL),
                TransportMode = HttpTransportMode.StreamableHttp,
                Name = "Text-to-Speech Client"
            });

            client = await McpClient.CreateAsync(clientTransport);
            isConnected = true;

            Debug.Log("Connected to MCP Text-to-Speech service.");

            // Optional: list available tools
            var tools = await client.ListToolsAsync();
            foreach (var tool in tools)
            {
                Debug.Log($"Tool: {tool.Name} - {tool.Description}");
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to connect to MCP endpoint {EndpointURL}: {ex.Message}\n{ex.StackTrace}");
            isConnected = false;
        }
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.L))
        {
            Debug.Log("L key pressed - requesting sample narration...");
            TestNarration();
        }
    }

    private void TestNarration()
    {
        // Enqueue test; playback will be handled by queue worker
        PlayNarration("Hello from Unity MCP test!", "test_user");
    }

    // ===== Changed: PlayNarration now enqueues instead of playing immediately =====
    public void PlayNarration(string text, string sender)
    {
        if (InterruptOnNewRequest)
        {
            InterruptAndClearQueue();
        }

        _ttsQueue.Enqueue((text, sender));

        if (!_queueWorkerRunning)
        {
            StartCoroutine(QueueWorker());
        }
    }

    // ===== New: optional external controls =====
    public void InterruptAndClearQueue()
    {
        _interruptCurrent = true;        // signal current playback to stop
        _ttsQueue.Clear();               // drop queued items
    }

    public int PendingCount => _ttsQueue.Count;

    // ===== New: processes the queue one item at a time =====
    private IEnumerator QueueWorker()
    {
        _queueWorkerRunning = true;

        while (_ttsQueue.Count > 0)
        {
            var (text, sender) = _ttsQueue.Dequeue();

            // Fetch or synthesize audio bytes
            var narrTask = NarrateAudio(text, sender);
            while (!narrTask.IsCompleted)
            {
                if (_interruptCurrent)
                {
                    // If interrupted before audio arrives, move on
                    _interruptCurrent = false;
                    break;
                }
                yield return null;
            }

            if (_interruptCurrent)
            {
                // Skip this item
                _interruptCurrent = false;
                continue;
            }

            var result = narrTask.Result;
            if (result == null || !result.Success || result.AudioBytes == null)
            {
                Debug.LogError($"Narration failed: {result?.Error ?? "Unknown error"}");
                // Continue to next item
                continue;
            }

            // Play and wait until finished or interrupted
            yield return PlayAudioFromBytesWithType(result.AudioBytes, result.AudioType, result.Extension, waitUntilFinished: true);
        }

        _queueWorkerRunning = false;
    }

    // Unchanged: talks to MCP and returns audio bytes
    public async Task<TtsResult> NarrateAudio(string text, string user_id)
    {
        var fail = new TtsResult { Success = false };

        if (!isConnected || client == null)
        {
            fail.Error = "MCP client not connected. Cannot send audio.";
            Debug.LogWarning(fail.Error);
            return fail;
        }

        try
        {
            Debug.Log($"Sending text to TTS tool: \"{text}\"");

            var result = await client.CallToolAsync(
                "narrate_text",
                new Dictionary<string, object>
                {
                    ["text"] = text,
                    ["user_id"] = user_id
                },
                cancellationToken: CancellationToken.None);

            if (result?.Content == null || result.Content.Count == 0)
            {
                fail.Error = "Tool returned no content blocks.";
                Debug.LogError(fail.Error);
                return fail;
            }

            var block = result.Content[0];
            if (!string.Equals(block.Type, "audio", StringComparison.OrdinalIgnoreCase))
            {
                var textBlock = block as TextContentBlock;
                fail.Error = $"First content block is not audio. Type='{block.Type}'. Message='{textBlock?.Text ?? "n/a"}'";
                Debug.LogError(fail.Error);
                return fail;
            }

            var audioBlock = block as AudioContentBlock;
            if (audioBlock == null)
            {
                fail.Error = $"Content[0] reported Type='audio' but runtime type is {block.GetType().FullName}.";
                Debug.LogError(fail.Error);
                return fail;
            }

            if (string.IsNullOrEmpty(audioBlock.Data))
            {
                fail.Error = "AudioContentBlock.Data is null or empty.";
                Debug.LogError(fail.Error);
                return fail;
            }

            byte[] audioBytes;
            try
            {
                audioBytes = Convert.FromBase64String(audioBlock.Data);
            }
            catch (Exception e)
            {
                fail.Error = $"Base64 decode failed: {e.Message}";
                Debug.LogError(fail.Error);
                return fail;
            }

            var mime = (audioBlock.MimeType ?? "audio/mpeg").ToLowerInvariant();
            AudioType audioType;
            string ext;
            switch (mime)
            {
                case "audio/wav":
                case "audio/x-wav":
                    audioType = AudioType.WAV;
                    ext = "wav";
                    break;
                case "audio/ogg":
                case "audio/opus":
                case "audio/ogg; codecs=opus":
                    audioType = AudioType.OGGVORBIS;
                    ext = "ogg";
                    break;
                case "audio/mpeg":
                case "audio/mp3":
                default:
                    audioType = AudioType.MPEG;
                    ext = "mp3";
                    break;
            }

            return new TtsResult
            {
                Success = true,
                AudioBytes = audioBytes,
                Mime = mime,
                AudioType = audioType,
                Extension = ext
            };
        }
        catch (Exception ex)
        {
            var msg = $"Error during narration: {ex.Message}";
            Debug.LogError(msg);
            return new TtsResult { Success = false, Error = msg };
        }
    }

    // ===== Changed: can optionally wait for clip to finish; supports interrupt =====
    private IEnumerator PlayAudioFromBytesWithType(byte[] audioBytes, AudioType audioType, string ext, bool waitUntilFinished)
    {
        string tempPath = System.IO.Path.Combine(Application.persistentDataPath, "tts_temp." + ext);
        System.IO.File.WriteAllBytes(tempPath, audioBytes);

        using (var req = UnityEngine.Networking.UnityWebRequestMultimedia.GetAudioClip("file://" + tempPath, audioType))
        {
            yield return req.SendWebRequest();

            if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success)
            {
                Debug.LogError("Error loading audio: " + req.error);
            }
            else
            {
                var clip = UnityEngine.Networking.DownloadHandlerAudioClip.GetContent(req);
                audioSource.clip = clip;
                audioSource.Play();

                if (waitUntilFinished)
                {
                    // Wait until either finished playing or an interrupt is requested
                    while (audioSource.isPlaying && !_interruptCurrent)
                    {
                        yield return null;
                    }

                    if (_interruptCurrent)
                    {
                        audioSource.Stop();
                        _interruptCurrent = false;
                    }
                }
            }
        }

        // Give filesystem a tiny breather, then try to delete temp
        yield return new WaitForSeconds(0.1f);
        try { System.IO.File.Delete(tempPath); } catch { }
    }

    private async void OnDestroy()
    {
        if (client != null)
        {
            Debug.Log("Closing MCP connection...");
            await client.DisposeAsync();
            client = null;
            isConnected = false;
        }

        clientTransport = null;

        // Best-effort: stop playback and clear queue
        if (audioSource != null && audioSource.isPlaying) audioSource.Stop();
        _ttsQueue.Clear();
        _queueWorkerRunning = false;
        _interruptCurrent = false;
    }
}
