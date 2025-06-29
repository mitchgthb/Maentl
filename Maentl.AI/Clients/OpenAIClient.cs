using Maentl.AI.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Maentl.AI.Clients
{
    public class OpenAIClient : IOpenAIClient
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<OpenAIClient> _logger;
        private readonly string _apiKey;
        private readonly string _model;

        public OpenAIClient(IConfiguration configuration, ILogger<OpenAIClient> logger)
        {
            _logger = logger;
            _httpClient = new HttpClient();

            // Get settings from configuration
            _apiKey = configuration["OpenAI:ApiKey"];
            _model = configuration["OpenAI:Model"] ?? "gpt-4.1";

            if (string.IsNullOrEmpty(_apiKey))
            {
                _logger.LogWarning("OpenAI not configured. Using mock responses.");
            }
            else
            {
                _logger.LogInformation("Initializing OpenAI client with model: {Model}", _model);
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
                _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            }
        }

        public async Task<string> GetCompletionAsync(string prompt)
        {
            try
            {
                // If API key is not configured, return a mock response
                if (string.IsNullOrEmpty(_apiKey))
                {
                    _logger.LogWarning("Using mock OpenAI response as no API key is configured");
                    return GetMockResponse();
                }

                _logger.LogInformation("Sending prompt to OpenAI: {Length} characters", prompt.Length);

                // Create request to the OpenAI API
                var requestBody = new
                {
                    model = _model,
                    messages = new[]
                    {
                        new { role = "system", content = "You are an AI assistant for a tax consultancy that helps categorize and enrich email content." },
                        new { role = "user", content = prompt }
                    },
                    temperature = 0.3,
                    max_tokens = 800
                };

                var content = new StringContent(
                    JsonSerializer.Serialize(requestBody),
                    Encoding.UTF8,
                    "application/json");

                // Send the request to OpenAI API
                var response = await _httpClient.PostAsync("https://api.openai.com/v1/chat/completions", content);
                
                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogError("OpenAI API error: {StatusCode}, {Content}", response.StatusCode, errorContent);
                    return GetMockResponse();
                }

                var responseContent = await response.Content.ReadAsStringAsync();
                var jsonResponse = JsonDocument.Parse(responseContent);
                var messageContent = jsonResponse.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("message")
                    .GetProperty("content")
                    .GetString() ?? string.Empty;

                _logger.LogInformation("Received response from OpenAI: {Length} characters", messageContent.Length);

                // Extract just the JSON part from the response if needed
                var jsonStartIndex = messageContent.IndexOf('{');
                var jsonEndIndex = messageContent.LastIndexOf('}');

                if (jsonStartIndex >= 0 && jsonEndIndex > jsonStartIndex)
                {
                    var jsonContent = messageContent.Substring(jsonStartIndex, jsonEndIndex - jsonStartIndex + 1);
                    _logger.LogInformation("Extracted JSON response: {Length} characters", jsonContent.Length);

                    // Validate JSON
                    try
                    {
                        JsonDocument.Parse(jsonContent);
                        return jsonContent;
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogError(ex, "Failed to parse JSON response, returning full content");
                        return messageContent;
                    }
                }

                return messageContent;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting completion from OpenAI");
                return GetMockResponse();
            }
        }

        private string GetMockResponse()
        {
            return @"{
                ""workType"": ""Billable"",
                ""effortHours"": 1.5,
                ""complexity"": 3,
                ""tags"": ""tax, documentation, client-communication"",
                ""notes"": ""This email appears to be related to client tax documentation. It requires moderate effort to address the queries and provide guidance on the tax documentation requirements.""
            }";
        }
    }
}
