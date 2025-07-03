namespace Maentl.AI.Models
{
    /// <summary>
    /// Represents a match between extracted text and a database entity
    /// </summary>
    /// <typeparam name="T">Type of the entity</typeparam>
    public class EntityMatch<T> where T : class
    {
        /// <summary>
        /// The matched entity
        /// </summary>
        public T Entity { get; set; }
        
        /// <summary>
        /// Confidence score of the match (0-1)
        /// </summary>
        public double Score { get; set; }
    }
    
    /// <summary>
    /// Non-generic version for use in interfaces and collections
    /// </summary>
    public class EntityMatch
    {
        /// <summary>
        /// The matched entity as an object
        /// </summary>
        public object Entity { get; set; }
        
        /// <summary>
        /// Confidence score of the match (0-1)
        /// </summary>
        public double Score { get; set; }
    }
}
