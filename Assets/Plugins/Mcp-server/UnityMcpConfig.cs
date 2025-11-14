using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using UnityEngine;

public static class UnityMcpConfig
{
    public static readonly CancellationTokenSource Cancellation = new CancellationTokenSource();

    // This holds the active SSE transport so POST /message can push into it.
    public static SseResponseStreamTransport CurrentTransport;

    public static readonly McpServerOptions Options = CreateOptions();

    private static McpServerOptions CreateOptions()
    {
        var handlers = new McpServerHandlers();

        // Advertise tools
        handlers.ListToolsHandler = (request, ct) =>
        {
            var tools = new List<Tool>();

            var schemaJson =
                "{ " +
                "  \"type\": \"object\", " +
                "  \"properties\": { " +
                "    \"message\": { " +
                "      \"type\": \"string\", " +
                "      \"description\": \"Message to log to the Unity console\" " +
                "    } " +
                "  }, " +
                "  \"required\": [\"message\"] " +
                "}";

            var inputSchema = JsonSerializer.Deserialize<JsonElement>(schemaJson);

            tools.Add(new Tool
            {
                Name = "log_to_unity",
                Description = "Logs a message to the Unity console.",
                InputSchema = inputSchema
            });

            var result = new ListToolsResult
            {
                Tools = tools
            };

            return new ValueTask<ListToolsResult>(result);
        };

        // Handle tool calls
        handlers.CallToolHandler = (request, ct) =>
        {
            if (request.Params == null || request.Params.Name == null)
            {
                throw new McpProtocolException("Missing tool name.", McpErrorCode.InvalidParams);
            }

            if (request.Params.Name == "log_to_unity")
            {
                if (request.Params.Arguments == null ||
                    !request.Params.Arguments.TryGetValue("message", out var messageValue))
                {
                    throw new McpProtocolException(
                        "Missing required argument 'message'.",
                        McpErrorCode.InvalidParams);
                }

                // messageValue is a JsonElement (struct), so no null-conditional
                var message = messageValue.ToString();

                Debug.Log("[MCP] " + message);

                // Use ContentBlock, not Content
                var contentBlocks = new List<ContentBlock>
                {
                    // In your SDK version, Type is read-only; just set Text
                    new TextContentBlock
                    {
                        Text = "Logged to Unity: " + message
                    }
                };

                var callResult = new CallToolResult
                {
                    Content = contentBlocks
                };

                return new ValueTask<CallToolResult>(callResult);
            }

            throw new McpProtocolException(
                "Unknown tool: '" + request.Params.Name + "'",
                McpErrorCode.InvalidRequest);
        };

        var options = new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "unity-http-mcp",
                Version = "1.0.0"
            },
            Handlers = handlers
        };

        return options;
    }
}
