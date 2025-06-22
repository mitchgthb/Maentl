using Maentl.SQL.Model;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DTO
{
    public class EmailDto
    {
        public string To { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public string HtmlBody { get; set; }
        public string Recipient { get; set; }
        public string Sender { get; set; }
        public string UserEmail { get => Sender; set => Sender = value; }
        public ICollection<string> Attachments { get; set; } = new List<string>();
        public string CC { get; set; }
        public DateTime SentTime { get; set; }
        public string ItemId { get; set; }
        public Guid? WorkId { get; set; }
        public virtual WorkEntry Work { get; set; }

    }

}
