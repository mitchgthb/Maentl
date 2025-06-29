using Maentl.SQL.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Text;
using System.Threading.Tasks;

namespace Maentl.SQL.Repository
{
    public class MaentlDbContext : DbContext
    {
        public MaentlDbContext(DbContextOptions<MaentlDbContext> options)
            : base(options) { }

        public DbSet<Activity> Activities { get; set; }
        public DbSet<AuditableEntityBase<Guid>> AuditableEntityBases { get; set; } // Not needed as a table, just for inheritance
        public DbSet<CalendarEntry> CalendarEntries { get; set; }
        public DbSet<CalendarEvent> CalendarEvents { get; set; }
        public DbSet<Contact> Contacts { get; set; }
        public DbSet<Customer> Customers { get; set; }
        public DbSet<CustomerGroup> CustomerGroups { get; set; }
        public DbSet<Document> Documents { get; set; }
        public DbSet<Email> Emails { get; set; }
        public DbSet<EmailActivity> EmailActivities { get; set; }
        public DbSet<EmailAttachment> EmailAttachments { get; set; }
        public DbSet<Employee> Employees { get; set; }
        public DbSet<EntityBase<Guid>> EntityBases { get; set; } // Not needed as a table, just for inheritance
        public DbSet<Expense> Expenses { get; set; }
        public DbSet<Payment> Payments { get; set; }
        // public DbSet<Person> People { get; set; }
        public DbSet<Project> Projects { get; set; }
        public DbSet<Tag> Tags { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<WorkEntry> WorkEntries { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Optional: model-level configurations, indices, etc.
            // Ignore base classes as tables
            modelBuilder.Ignore<EntityBase<Guid>>();
            modelBuilder.Ignore<AuditableEntityBase<Guid>>();
            // Configure SharePointUploadResult as keyless
            modelBuilder.Entity<SharePointUploadResult>().HasNoKey();
        }
    }
}
