using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using static BudgetManager.Infrastructure.Import.FileFields;

namespace BudgetManager.Infrastructure.Import;

/// <summary>An account from the file, checked, with its records oldest first; <see cref="OwnerField"/> is where its owner is, for a refusal about them.</summary>
internal sealed record CheckedAccount(
    string Name, AccountKind Kind, string? Institution, string OwnerField, string? Owner, bool FollowsReturn, IReadOnlyList<AccountRecord> Records);

/// <summary>
/// The wealth import file (#182, D35), checked before the database is touched, as <see cref="ImportFile"/> is: every
/// field is there, and every value follows the app's own rules for an account and its records (<see cref="AccountRules"/>,
/// <see cref="Dates.ValidUntilToday"/>). The first problem is refused, named by where it is in the file
/// (<c>accounts[2].records[7].contribution</c>).
/// <list type="bullet">
/// <item>An account has at least one record (it imports a history) and at most one a day.</item>
/// <item>Two accounts of one institution can't share a name (<see cref="AccountNames"/>).</item>
/// </list>
/// </summary>
internal static class WealthImportFile
{
    private static readonly string AccountsField = Field(nameof(WealthImportRequest.Accounts));
    private static readonly string NameField = Field(nameof(ImportAccountRequest.Name));
    private static readonly string KindField = Field(nameof(ImportAccountRequest.Kind));
    private static readonly string InstitutionField = Field(nameof(ImportAccountRequest.Institution));
    private static readonly string OwnerField = Field(nameof(ImportAccountRequest.Owner));
    private static readonly string FollowsReturnField = Field(nameof(ImportAccountRequest.FollowsReturn));
    private static readonly string RecordsField = Field(nameof(ImportAccountRequest.Records));
    private static readonly string RecordedOnField = Field(nameof(ImportAccountRecordRequest.RecordedOn));
    private static readonly string ValueBeforeField = Field(nameof(ImportAccountRecordRequest.ValueBefore));
    private static readonly string ContributionField = Field(nameof(ImportAccountRecordRequest.Contribution));

    /// <summary>The file's accounts checked, in its order, or a refusal at the first field that breaks a rule.</summary>
    public static IReadOnlyList<CheckedAccount> Checked(WealthImportRequest request, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(request);
        var items = Items(request.Accounts, AccountsField);
        if (items.Count == 0)
        {
            throw new InvalidValueException(AccountsField, "List at least one account.");
        }

        var names = new HashSet<(string?, string)>(AccountNames.Comparer);
        var accounts = new List<CheckedAccount>();
        foreach (var (item, field) in items)
        {
            var account = CheckedAccount(item, field, time);
            if (!names.Add((account.Institution, account.Name)))
            {
                throw new InvalidValueException($"{field}.{NameField}", $"Another account of its institution is named '{account.Name}' (upper and lower case count as the same).");
            }

            accounts.Add(account);
        }

        return accounts;
    }

    private static CheckedAccount CheckedAccount(ImportAccountRequest account, string field, TimeProvider time)
    {
        var name = Names.Valid(account.Name, $"{field}.{NameField}", "name for an account");
        var kind = Required(account.Kind, $"{field}.{KindField}");
        var institution = AccountRules.Institution(account.Institution, $"{field}.{InstitutionField}");
        var owner = account.Owner is null ? null : Names.Valid(account.Owner, $"{field}.{OwnerField}", "member name");
        var followed = AccountRules.FollowsReturn(Required(account.FollowsReturn, $"{field}.{FollowsReturnField}"), kind, $"{field}.{FollowsReturnField}");
        return new CheckedAccount(name, kind, institution, $"{field}.{OwnerField}", owner, followed, CheckedRecords(account.Records, $"{field}.{RecordsField}", followed, time));
    }

    private static List<AccountRecord> CheckedRecords(IReadOnlyList<ImportAccountRecordRequest?>? requested, string recordsField, bool followed, TimeProvider time)
    {
        var items = Items(requested, recordsField);
        if (items.Count == 0)
        {
            throw new InvalidValueException(recordsField, "List at least one record.");
        }

        var days = new HashSet<DateOnly>();
        var records = new List<AccountRecord>();
        foreach (var (item, field) in items)
        {
            var on = Dates.ValidUntilToday(Required(item.RecordedOn, $"{field}.{RecordedOnField}"), time, $"{field}.{RecordedOnField}");
            if (!days.Add(on))
            {
                throw new InvalidValueException($"{field}.{RecordedOnField}", $"Its account has another record on {on:yyyy-MM-dd}: at most one a day.");
            }

            var value = AccountRules.ValueBefore(Required(item.ValueBefore, $"{field}.{ValueBeforeField}"), $"{field}.{ValueBeforeField}");
            var contribution = AccountRules.Contribution(Required(item.Contribution, $"{field}.{ContributionField}"), value, followed, $"{field}.{ContributionField}");
            records.Add(new AccountRecord(on, value, contribution));
        }

        return [.. records.OrderBy(r => r.On)];
    }
}
