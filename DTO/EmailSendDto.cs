using System;

namespace DTO
{
    public class EmailSendDto
    {
        public string To { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public Guid? ProjectId { get; set; }
    }
}
