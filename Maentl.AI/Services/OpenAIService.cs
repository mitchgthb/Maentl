using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Microsoft.Extensions.Logging;
using OpenAI_API;
using OpenAI_API.Chat;
using OpenAI_API.Models;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Service for interacting with OpenAI GPT models
    /// </summary>
    public class OpenAIService : IOpenAIService
    {
        private readonly OpenAIAPI _openAIAPI;
        private readonly ILogger<OpenAIService> _logger;
        private readonly string _defaultModel = "gpt-4o";
        
        /// <summary>
        /// Constructor
        /// </summary>
        public OpenAIService(string apiKey, ILogger<OpenAIService> logger)
        {
            _openAIAPI = new OpenAIAPI(apiKey);
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<string> CompletePromptAsync(string prompt)
        {
            try
            {
                var chatRequest = new ChatRequest()
                {
                    Model = _defaultModel,
                    Temperature = 0.2,
                    MaxTokens = 2048,
                    Messages = new List<ChatMessage>
                    {
                        new ChatMessage(ChatMessageRole.User, prompt)
                    }
                };

                var response = await _openAIAPI.Chat.CreateChatCompletionAsync(chatRequest);
                return response.Choices[0].Message.Content;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error completing prompt with OpenAI: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task<string> ExtractInformationAsync(string systemPrompt, string textContent)
        {
            try
            {
                var chatRequest = new ChatRequest()
                {
                    Model = _defaultModel,
                    Temperature = 0.1, // Lower temperature for more deterministic extraction
                    MaxTokens = 2048,
                    ResponseFormat = "json_object", // Request JSON format
                    Messages = new List<ChatMessage>
                    {
                        new ChatMessage(ChatMessageRole.System, systemPrompt),
                        new ChatMessage(ChatMessageRole.User, textContent)
                    }
                };

                var response = await _openAIAPI.Chat.CreateChatCompletionAsync(chatRequest);
                var result = response.Choices[0].Message.Content;
                
                // Validate JSON structure
                try
                {
                    // Try parsing to ensure it's valid JSON
                    JsonDocument.Parse(result);
                }
                catch (JsonException)
                {
                    _logger.LogWarning("OpenAI returned non-JSON response despite JSON format request: {Response}", result);
                    
                    // Attempt to fix the response by wrapping in JSON
                    result = $"{{\"extractedText\": \"{result.Replace("\"", "\\\"")}\"}}";
                }
                
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error extracting information with OpenAI: {Message}", ex.Message);
                throw;
            }
        }
    }
}
