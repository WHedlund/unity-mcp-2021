using System.Threading.Tasks;
using EmbedIO;
using EmbedIO.WebApi;
using UnityEngine;

public class UnityMcpHttpServer : MonoBehaviour
{
    [SerializeField]
    public int port = 8000;

    private WebServer _server;

    private void Awake()
    {
        //var url = "http://localhost:" + port + "/";
        var url = "http://127.0.0.1:8888/";

        _server = new WebServer(options => options
                .WithUrlPrefix(url)
                .WithMode(HttpListenerMode.EmbedIO))
            .WithWebApi("/mcp", m => m.WithController<McpController>());

        Debug.Log("[MCP] Starting HTTP MCP server at " + url + "mcp/sse");

        _ = RunServerAsync();
    }

    private async Task RunServerAsync()
    {
        try
        {
            await _server.RunAsync(UnityMcpConfig.Cancellation.Token);
        }
        catch (System.OperationCanceledException)
        {
            // Expected during shutdown
        }
    }

    private void OnDestroy()
    {
        UnityMcpConfig.Cancellation.Cancel();

        if (_server != null)
        {
            _server.Dispose();
            _server = null;
        }
    }
}
