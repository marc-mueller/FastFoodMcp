using System.Net.Http.Json;
using System.Text.Json;

namespace FastFoodMcpHttp.IntegrationTests;

internal static class McpRequests
{
    public static HttpRequestMessage Create(string method, object parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters })
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        return request;
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
            return JsonSerializer.Deserialize<JsonElement>(text);
        var data = text.Split('\n').First(line => line.StartsWith("data: ", StringComparison.Ordinal));
        return JsonSerializer.Deserialize<JsonElement>(data[6..]);
    }
}
