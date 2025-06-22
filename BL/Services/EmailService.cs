using BL.Interfaces;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using System.Threading.Tasks;

namespace BL.Services
{
    public class EmailService : IEmailService
    {
        private readonly MaentlDbContext _context;
        public EmailService(MaentlDbContext context)
        {
            _context = context;
        }

        public async Task<Email> SaveEmailAsync(Email email)
        {
            if (email.Id == default)
            {
                _context.Emails.Add(email);
            }
            else
            {
                _context.Emails.Update(email);
            }
            await _context.SaveChangesAsync();
            return email;
        }
    }
}
