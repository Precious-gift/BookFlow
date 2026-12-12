using System.Net.Mail;
using BookFlow.Application.Interfaces;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Services;

namespace BookFlow.Application.Services;

public sealed class CustomerMatchingService(ICustomerMatchingStore store, PhoneNormalizationService normalizer)
{
    public async Task<Customer> MatchAsync(Guid businessId, string phone, string? name, string? email = null,
        string? region = null, CancellationToken cancellationToken = default)
    {
        if (businessId == Guid.Empty) throw new ArgumentException("Business is required.", nameof(businessId));
        var identity = normalizer.Normalize(phone, region);
        var cleanName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (cleanName?.Length > 100) throw new ArgumentException("Name exceeds 100 characters.", nameof(name));
        var cleanEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        if (cleanEmail is not null && (cleanEmail.Length > 256 || !MailAddress.TryCreate(cleanEmail, out var address) || address.Address != cleanEmail))
            throw new ArgumentException("Email is invalid.", nameof(email));
        var customer = await store.FindForUpdateAsync(businessId, identity.Value, identity.IsValid, cancellationToken);
        if (customer is null)
        {
            if (cleanName is null) throw new ArgumentException("Name is required for a new customer.", nameof(name));
            customer = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, NormalizedPhone = identity.Value, IsPhoneValid = identity.IsValid, Name = cleanName, Email = cleanEmail };
            store.Add(customer);
        }
        else
        {
            if (cleanName is not null) customer.Name = cleanName;
            if (cleanEmail is not null) customer.Email = cleanEmail;
        }
        await store.SaveChangesAsync(cancellationToken);
        return customer;
    }
}
