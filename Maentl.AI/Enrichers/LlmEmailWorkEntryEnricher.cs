using System.Text;
using System.Text.Json;
using Maentl.AI.Interfaces;
using Maentl.DTO;
using Maentl.Enums;
using Maentl.SQL.Model;

namespace Maentl.AI.Enrichers
{
    public class LlmEmailWorkEntryEnricher : IEmailWorkEntryEnricher
    {
        private readonly IEmailSanitizer _sanitizer;
        private readonly IOpenAIClient _llmClient;

        public LlmEmailWorkEntryEnricher(IEmailSanitizer sanitizer, IOpenAIClient llmClient)
        {
            _sanitizer = sanitizer;
            _llmClient = llmClient;
        }

        public async Task<WorkEntryDto> EnrichAsync(EmailActivity email)
        {
            var prompt = BuildPrompt(email);
            var response = await _llmClient.GetCompletionAsync(prompt);
            var workEntry = ParseResponse(response, email);
            workEntry.WordCount = CountWords(email.Body);
            return workEntry;
        }

        // Utility to count words in a string
        private int CountWords(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            var words = text.Split(new char[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return words.Length;
        }

        private WorkEntryDto ParseResponse(string response, EmailActivity email)
        {
            var workEntry = new WorkEntryDto
            {
                Description = email.Subject, // Default to the subject if we can't parse a better description
                EffortHours = 1.0, // Default effort
                WorkType = WorkTypeEnum.Other // Default type
            };

            try
            {
                // Log the raw response for debugging
                Console.WriteLine($"Raw LLM response: {response}");

                // Extract the JSON part from the response
                int startIndex = response.IndexOf('{');
                int endIndex = response.LastIndexOf('}');

                if (startIndex < 0 || endIndex <= startIndex)
                {
                    Console.WriteLine("Failed to find valid JSON boundaries in the response");
                    Console.WriteLine($"Response: {response}");
                    return workEntry; // Return default values if JSON not found
                }

                string jsonPart = response.Substring(startIndex, endIndex - startIndex + 1);
                Console.WriteLine($"Extracted JSON part: {jsonPart}");

                Dictionary<string, JsonElement> responseObj;
                try
                {
                    responseObj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(jsonPart);
                    Console.WriteLine("Successfully parsed JSON");
                }
                catch (JsonException jsonEx)
                {
                    Console.WriteLine($"JSON parsing error: {jsonEx.Message}");
                    return workEntry; // Return default values if JSON parsing fails
                }

                // Parse work type
                try
                {
                    if (responseObj.TryGetValue("workType", out var workTypeElement) && workTypeElement.ValueKind == JsonValueKind.String)
                    {
                        string workTypeStr = workTypeElement.GetString();
                        Console.WriteLine($"Found workType in response: {workTypeStr}");

                        if (Enum.TryParse(workTypeStr, true, out WorkTypeEnum workType))
                        {
                            workEntry.WorkType = workType;
                            Console.WriteLine($"Successfully parsed workType to enum: {workType}");
                        }
                        else
                        {
                            Console.WriteLine($"Failed to parse workType '{workTypeStr}' to a valid WorkTypeEnum");
                        }
                    }
                    else
                    {
                        Console.WriteLine("No valid workType found in the response");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing workType: {ex.Message}");
                }

                // Parse effort hours
                try
                {
                    if (responseObj.TryGetValue("effortHours", out var effortElement))
                    {
                        Console.WriteLine($"Found effortHours in response, type: {effortElement.ValueKind}");

                        double effortHours = 0;
                        if (effortElement.ValueKind == JsonValueKind.Number)
                        {
                            effortHours = effortElement.GetDouble();
                            Console.WriteLine($"Parsed effortHours directly as number: {effortHours}");
                        }
                        else if (effortElement.ValueKind == JsonValueKind.String &&
                                double.TryParse(effortElement.GetString(), out effortHours))
                        {
                            Console.WriteLine($"Parsed effortHours from string: {effortHours}");
                        }

                        if (effortHours > 0)
                        {
                            workEntry.EffortHours = effortHours;
                        }
                        else
                        {
                            Console.WriteLine($"effortHours value was not positive: {effortHours}");
                        }
                    }
                    else
                    {
                        Console.WriteLine("No effortHours found in response");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing effortHours: {ex.Message}");
                }

                // Parse tags
                try
                {
                    if (responseObj.TryGetValue("tags", out var tagsElement) && tagsElement.ValueKind == JsonValueKind.String)
                    {
                        var tagTitles = tagsElement.GetString()?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(tag => new Tag { Title = tag.Trim() })
                            .ToList();

                        if (tagTitles != null)
                        {
                            workEntry.Tags = tagTitles;
                            Console.WriteLine($"Parsed tags: {string.Join(", ", tagTitles.Select(t => t.Title))}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing tags: {ex.Message}");
                }

                // Parse description (notes)
                try
                {
                    if (responseObj.TryGetValue("notes", out var notesElement) && notesElement.ValueKind == JsonValueKind.String)
                    {
                        workEntry.Description = notesElement.GetString();
                        Console.WriteLine($"Found description (from notes): {workEntry.Description?.Substring(0, Math.Min(50, workEntry.Description?.Length ?? 0))}...");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing notes/description: {ex.Message}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Overall error in ParseResponse: {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }

            Console.WriteLine($"Final workEntry: Type={workEntry.WorkType}, Hours={workEntry.EffortHours}, Description={workEntry.Description?.Substring(0, Math.Min(30, workEntry.Description?.Length ?? 0))}...");
            return workEntry;
        }

        private string BuildPrompt(EmailActivity email)
        {
            var subject = _sanitizer.Sanitize(email.Subject);
            var body = _sanitizer.Sanitize(email.Body);
            
            // Dynamically get all valid WorkType enum values
            var workTypeOptions = string.Join(",\n                ", Enum.GetNames(typeof(WorkTypeEnum)));

            // Use StringBuilder for more reliable prompt construction
            var promptBuilder = new StringBuilder();
            promptBuilder.AppendLine("You are an AI assistant for a tax consultancy. Analyze the following email:");
            promptBuilder.AppendLine();
            promptBuilder.AppendLine($"Subject: {subject}");
            promptBuilder.AppendLine($"Body: {body}");
            promptBuilder.AppendLine();
            promptBuilder.AppendLine("Estimate:");
            promptBuilder.AppendLine("- WorkType (you MUST use one of these exact values):");
            promptBuilder.AppendLine($"    {workTypeOptions}");
            promptBuilder.AppendLine("- EffortHours (numeric value representing hours of work)");
            promptBuilder.AppendLine("- Complexity (number between 1-5)");
            promptBuilder.AppendLine("- Tags (comma-separated keywords)");
            promptBuilder.AppendLine("- Billing Notes (detailed summary for billing purposes)");
            promptBuilder.AppendLine();
            promptBuilder.AppendLine("Output JSON:");
            promptBuilder.AppendLine("{");
            promptBuilder.AppendLine("  \"workType\": \"...\",  // MUST be one of the exact enum values listed above");
            promptBuilder.AppendLine("  \"effortHours\": 0.0,");
            promptBuilder.AppendLine("  \"complexity\": 0,");
            promptBuilder.AppendLine("  \"tags\": \"...\",");
            promptBuilder.AppendLine("  \"notes\": \"...\"");
            promptBuilder.AppendLine("}");

            return promptBuilder.ToString();
        }
    }
}
