using System.Net.Mail;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Validation;
using BookFlow.Domain.Services;
using BookFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class CustomerDetailsService(BookFlowDbContext db, PhoneNormalizationService normalizer) : ICustomerDetailsService
{
    public async Task<CustomerDetails> GetAsync(Guid businessId, Guid id, CancellationToken cancellationToken)
    {
        var profile = await db.Customers.AsNoTracking().Where(c => c.BusinessId == businessId && c.Id == id)
            .Select(c => new { c.Id, c.Name, c.NormalizedPhone, c.IsPhoneValid, c.Email, c.Notes })
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Customer not found.");
        var history = await db.Appointments.AsNoTracking().Where(a => a.BusinessId == businessId && a.CustomerId == id)
            .OrderByDescending(a => a.StartTime).ThenBy(a => a.Id)
            .Select(a => new CustomerAppointmentHistory(a.Id, DateTime.SpecifyKind(a.StartTime, DateTimeKind.Utc),
                a.Status.ToString(), a.ServiceNameSnapshot, a.ServicePriceSnapshot)).ToArrayAsync(cancellationToken);
        return new(profile.Id, profile.Name, profile.NormalizedPhone, profile.IsPhoneValid, profile.Email, profile.Notes, history);
    }

    public async Task<CustomerDetails> UpdateAsync(Guid businessId, Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.BusinessId == businessId && c.Id == id, cancellationToken)
            ?? throw new NotFoundException("Customer not found.");
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100)
            errors["name"] = ["Name is required and must not exceed 100 characters."];
        if (request.Notes?.Length > 2000) errors["notes"] = ["Notes must not exceed 2000 characters."];
        var email = request.Email?.Trim();
        if (email is not null && (request.Email!.Length > 256 || !MailAddress.TryCreate(email, out var address) || address.Address != email))
            errors["email"] = ["Supply a valid email of at most 256 characters."];
        if (!BookingValidation.IsPhoneRegionValid(request.PhoneRegion))
            errors["phoneRegion"] = ["Supply an ISO 3166-1 alpha-2 region or omit it."];
        NormalizedPhone? phone = null;
        try { phone = normalizer.Normalize(request.Phone!, request.PhoneRegion?.ToUpperInvariant()); }
        catch (ArgumentException) { errors["phone"] = ["Supply a phone with a 1 to 50 character normalized identity and no extension."]; }
        if (errors.Count != 0) throw new ValidationException(errors);
        if (await db.Customers.AnyAsync(c => c.BusinessId == businessId && c.Id != id &&
                c.NormalizedPhone == phone!.Value && c.IsPhoneValid == phone.IsValid, cancellationToken))
            throw PhoneCollision();

        // One SaveChanges UPDATE is atomic. The unique index also guards races after the precheck.
        customer.Name = request.Name!;
        customer.NormalizedPhone = phone!.Value;
        customer.IsPhoneValid = phone.IsValid;
        customer.Email = email;
        customer.Notes = request.Notes;
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && sql.Number is 2601 or 2627 &&
            sql.Message.Contains("'IX_Customers_BusinessId_NormalizedPhone_IsPhoneValid'", StringComparison.Ordinal))
        {
            // Do not leave rejected modifications in this request's unit of work.
            db.Entry(customer).State = EntityState.Detached;
            throw PhoneCollision();
        }
        return await GetAsync(businessId, id, cancellationToken);
    }

    private static ConflictException PhoneCollision() => new("Phone identity belongs to another customer in this business.");
}
