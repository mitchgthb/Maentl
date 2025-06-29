using Maentl.Enums;
using Maentl.SQL.Model;
using Maentl.SQL.Repository;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Maentl.SQL.Data
{
    public static class DataSeeder
    {
        public static void Initialize(MaentlDbContext context)
        {
            context.Database.EnsureCreated();

            if (context.Users.Any() || context.Customers.Any()) return; // DB has been seeded

            var systemUser = "system.seeder@maentl.com";
            var now = DateTime.UtcNow;

            // --- Seeding Core Entities ---

            var customerGroup = new CustomerGroup
            {
                Id = Guid.NewGuid(),
                Name = "Premium Partners",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var customer = new Customer
            {
                Id = Guid.NewGuid(),
                Company = "Innovate Corp",
                GroupId = customerGroup.Id,
                WebPageUrl = "http://innovatecorp.com",
                Note = "Key client for Q3",
                TaxId = "ICORP12345",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var project = new Project
            {
                Name = "Project Titan",
                Description = "Cloud infrastructure migration.",
                OwnerEmail = "project.manager@maentl.com",
                Status = ProjectStatus.Active,
                Deadline = now.AddMonths(6),
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var contact = new Contact
            {
                Id = Guid.NewGuid(),
                Email = "contact@innovatecorp.com",
                CustomerId = customer.Id,
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                BillingRate = 200.0m,
                Currency = CurrencyEnum.Dollar,
                ADUserID = "E001",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var tag = new Tag
            {
                Id = Guid.NewGuid(),
                Title = "High-Priority",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var workEntry = new WorkEntry
            {
                UserEmail = systemUser,
                SourceType = WorkSource.Email,
                SourceReference = "Initial Setup",
                StartTime = now.AddHours(-2),
                EndTime = now,
                EffortHours = 2,
                EffortMethod = EffortMethod.Manual,
                WorkType = WorkTypeEnum.Billable,
                Status = WorkState.Approved,
                Description = "Seeded work entry for initial project setup.",
                InternalComment = "This is a system-generated entry.",
                IsBillable = true,
                IsApproved = true,
                ApprovedBy = systemUser,
                ApprovedAt = now,
                ProjectId = project.Id,
                CustomerId = customer.Id,
                CreatedAt = now,
                CreatedBy = systemUser,
                ModifiedAt = now,
                ModifiedBy = systemUser
            };

            var email = new Email
            {
                Id = Guid.NewGuid(),
                Subject = "Project Titan Kickoff",
                Body = "This is the body of the kickoff email.",
                HtmlBody = "<p>This is the HTML body of the kickoff email.</p>",
                Recipent = "contact@innovatecorp.com",
                Sender = systemUser,
                SentTime = now.AddDays(-1),
                ItemId = "AAMkAGI2Z...",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var document = new Document
            {
                Id = Guid.NewGuid(),
                Title = "Project Plan",
                Description = "Initial project plan for Project Titan.",
                FileName = "Project_Titan_Plan.docx",
                FilePath = "/documents/Project_Titan_Plan.docx",
                ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                SourceSystem = SourceSystem.SharePoint, 
                Type = DocumentType.Word,
                CreatedBy = systemUser,
                ModifiedAt = now,
                ProjectId = project.Id,
                FileSize = 20480,
                CreatedAt = now, 
                ModifiedBy = systemUser
            };

            var emailActivity = new EmailActivity
            {
                Id = Guid.NewGuid(),
                MessageId = "activity-id-12345",
                Sender = "client@example.com",
                Recipient = systemUser,
                Subject = "Quick question about Project Titan",
                SentAt = now.AddHours(-3),
                UserEmail = systemUser,
                Body = "Just a quick question regarding the timeline.",
                CreatedAt = now, CreatedBy = systemUser, ModifiedAt = now, ModifiedBy = systemUser
            };

            var user1 = new User { DisplayName = "Alice Test", Email = "alice@example.com", Role = UserRole.Consultant };
            var user2 = new User { DisplayName = "Bob Mock", Email = "bob@example.com", Role = UserRole.Manager };

            var customerGroup2 = new CustomerGroup
            {
                Id = Guid.NewGuid(),
                Name = "Key Accounts",
                CreatedAt = now, CreatedBy = "seed", ModifiedAt = now, ModifiedBy = "seed"
            };

            var customer2 = new Customer
            {
                Id = Guid.NewGuid(),
                Company = "Innovate Corp",
                GroupId = customerGroup2.Id,
                CreatedAt = now, CreatedBy = "seed", ModifiedAt = now, ModifiedBy = "seed"
            };

            var project2 = new Project
            {
                Name = "Client Audit 2025",
                Description = "Annual audit for client X",
                OwnerEmail = "bob@example.com",
                Status = ProjectStatus.Active,
                Deadline = now.AddDays(30),
                CreatedBy = "seed", 
                ModifiedBy = "seed",
            };

            var document2 = new Document
            {
                Id = Guid.NewGuid(),
                Title = "Kickoff Document",
                Description = "Meeting notes",
                FilePath = "https://sharepoint.com/docs/kickoff.pdf",
                SourceSystem = SourceSystem.SharePoint,
                Type = DocumentType.PDF,
                CreatedBy = "alice@example.com",
                CreatedAt = now,
                ModifiedBy = "seed",
                ProjectId = project2.Id 
            };

            var calendarEvent = new CalendarEvent
            {
                Subject = "Project Kickoff",
                Location = "Teams",
                StartTime = now.AddDays(-1).AddHours(10),
                EndTime = now.AddDays(-1).AddHours(11),
                OrganizerEmail = "bob@example.com",
                AttendeeEmail = "alice@example.com",
                UserEmail = "alice@example.com",
                SourceSystem = SourceSystem.Outlook,
                CreatedBy = "seed", ModifiedBy = "seed"
            };

            var emailActivity2 = new EmailActivity
            {
                Id = Guid.NewGuid(),
                MessageId = "MSG-001",
                Sender = "manager@example.com",
                Recipient = "alice@example.com",
                Subject = "Final report submission required",
                SentAt = now.AddDays(-2),
                EstimatedEffortMinutes = 45,
                ParsingStrategy = "KeywordWeighted",
                Tags = "report,deadline,finance",
                UserEmail = "alice@example.com",
                Body = "Please submit the final report by EOD.",
                CreatedAt = now, CreatedBy = "seed", ModifiedAt = now, ModifiedBy = "seed"
            };

            context.CustomerGroups.Add(customerGroup);
            context.CustomerGroups.Add(customerGroup2);
            context.Customers.Add(customer);
            context.Customers.Add(customer2);
            context.Projects.Add(project);            
            context.Projects.Add(project2);
            context.Contacts.Add(contact);
            context.Employees.Add(employee);
            context.Tags.Add(tag);
            context.WorkEntries.Add(workEntry);
            context.Emails.Add(email);
            context.Documents.Add(document);            
            context.Documents.Add(document2);
            context.EmailActivities.Add(emailActivity);            
            context.EmailActivities.Add(emailActivity2);
            context.Users.AddRange(user1, user2);
            context.CalendarEvents.Add(calendarEvent);

            context.SaveChanges();
        }
    }
}
