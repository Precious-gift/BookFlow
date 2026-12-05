using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.BusinessProfile;

public sealed class UpdateBusinessProfileRequest
{
    public string? Name { get; set; }
    public string? Slug { get; set; }
    public string? TimeZoneId { get; set; }
    public string? CurrencyCode { get; set; }
    public string? CurrencySymbol { get; set; }
    public string? Bio { get; set; }
    public string? LogoUrl { get; set; }

    private string? _category;
    private string? _address;
    private string? _phone;
    private string? _email;
    private bool _categorySpecified;
    private bool _addressSpecified;
    private bool _phoneSpecified;
    private bool _emailSpecified;

    public string? Category
    {
        get => _category;
        set
        {
            _categorySpecified = true;
            _category = value;
        }
    }

    public string? Address
    {
        get => _address;
        set
        {
            _addressSpecified = true;
            _address = value;
        }
    }

    public string? Phone
    {
        get => _phone;
        set
        {
            _phoneSpecified = true;
            _phone = value;
        }
    }

    public string? Email
    {
        get => _email;
        set
        {
            _emailSpecified = true;
            _email = value;
        }
    }

    [JsonIgnore]
    public bool IsCategorySpecified => _categorySpecified;

    [JsonIgnore]
    public bool IsAddressSpecified => _addressSpecified;

    [JsonIgnore]
    public bool IsPhoneSpecified => _phoneSpecified;

    [JsonIgnore]
    public bool IsEmailSpecified => _emailSpecified;
}
