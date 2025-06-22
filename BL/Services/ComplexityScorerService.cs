using BL.Interfaces;
using Maentl.SQL.Model;

namespace BL.Services
{
    // Implementation of IComplexityScorer for the new Email model
    public class ComplexityScorerService : IComplexityScorer
    {
        public int Score(Email email)
        {
            // Simple heuristic: longer emails or those with attachments are more complex
            int baseScore = 1;
            if (!string.IsNullOrEmpty(email.Body) && email.Body.Length > 500)
                baseScore += 2;

            if (email.Subject != null && email.Subject.ToLower().Contains("urgent"))
                baseScore += 2;
            return Math.Min(baseScore, 10);
        }
    }
}
