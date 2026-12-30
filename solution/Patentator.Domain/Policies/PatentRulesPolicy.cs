using Patentator.Domain.Entities;
using Patentator.Domain.Models;

namespace Patentator.Domain.Policies;

public class PatentRulesPolicy(PatentRulesConfig config)
{
    public EligibilityResult CheckEligibility(User profile)
    {
        if (profile.IsEligibleForPatent(config))
        {
            return new EligibilityResult(true);
        }

        var countries = string.Join(", ", config.EligibleCitizenships.OrderBy(x => x, StringComparer.Ordinal));
        return new EligibilityResult(
            false,
            $"Услуга оформления патента по п. 6.1 применяется только к гражданам: {countries}, " +
            "без статуса ВКС, членов семей ВКС, участников программы переселения и членов их семей.");
    }

    public decimal CalculateNdflAmount(int paidMonthsCount) =>
        Math.Round(config.NdflMonthlyRate * paidMonthsCount, 2, MidpointRounding.AwayFromZero);

    public DeadlineInfo CalculateDeadline(DateOnly entryDate, DateOnly referenceDate)
    {
        var dueDate = entryDate.AddDays(config.SubmissionDeadlineDays);
        return new DeadlineInfo(dueDate, referenceDate > dueDate);
    }

    public DeadlineInfo CalculateDeadlineForUser(User profile, DateOnly referenceDate)
    {
        var dueDate = profile.EntryDate.AddDays(config.SubmissionDeadlineDays);
        return new DeadlineInfo(dueDate, !profile.IsEntryWithin30Days(referenceDate, config));
    }

    public DateOnly CalculatePatentPickupDeadline(DateOnly entryDate) =>
        entryDate.AddDays(config.PickupDeadlineDays);
}

public class ApplicationValidator(PatentRulesConfig config)
{
    public ValidationResult ValidatePaymentInitiation(InitiateNdflPaymentCommand command)
    {
        var errors = new List<string>();
        if (command.PaidMonthsCount < 1 || command.PaidMonthsCount > config.MaxPaidMonths)
        {
            errors.Add($"Количество оплаченных месяцев должно быть от 1 до {config.MaxPaidMonths}.");
        }

        if (config.NdflMonthlyRate <= 0)
        {
            errors.Add("Тариф аванса НДФЛ не настроен в конфигурации.");
        }

        return new ValidationResult(errors.Count == 0, errors);
    }

    public ValidationResult Validate(
        SubmitApplicationCommand command,
        Division division,
        DateOnly? currentDate = null)
    {
        var today = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var errors = new List<string>();

        if (command.PaymentId <= 0)
        {
            errors.Add("Выберите подтвержденный авансовый платеж НДФЛ.");
        }

        if (command.EntryDate > today)
        {
            errors.Add("Дата въезда в РФ не может быть в будущем.");
        }

        if (string.IsNullOrWhiteSpace(command.StayAddress))
        {
            errors.Add("Укажите адрес пребывания в РФ.");
        }
        else if (!division.ServesAddress(command.StayAddress))
        {
            errors.Add("Выбранное подразделение не обслуживает указанный адрес пребывания.");
        }

        if (string.IsNullOrWhiteSpace(command.PassportSeries) || string.IsNullOrWhiteSpace(command.PassportNumber))
        {
            errors.Add("Укажите серию и номер паспорта.");
        }

        if (command.Documents.Any(doc => string.IsNullOrWhiteSpace(doc.FileName) || doc.Content.Length == 0))
        {
            errors.Add("Загружаемые документы не должны быть пустыми.");
        }

        var providedTypes = command.Documents
            .Where(doc => !string.IsNullOrWhiteSpace(doc.FileName) && doc.Content.Length > 0)
            .Select(doc => doc.DocType)
            .ToHashSet();

        var missing = config.RequiredDocTypes
            .OrderBy(x => x.ToString(), StringComparer.Ordinal)
            .Where(docType => !providedTypes.Contains(docType))
            .Select(docType => docType.ToString())
            .ToList();

        if (missing.Count > 0)
        {
            errors.Add($"Отсутствуют обязательные документы: {string.Join(", ", missing)}.");
        }

        return new ValidationResult(errors.Count == 0, errors);
    }

    public ValidationResult ValidateRevision(
        SubmitRevisionCommand command,
        Division division,
        DateOnly? currentDate = null,
        DateOnly? referenceDate = null,
        PatentApplication? currentApplication = null)
    {
        var today = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var errors = new List<string>();

        if (command.UpdatedEntryDate > today)
        {
            errors.Add("Дата въезда в РФ не может быть в будущем.");
        }

        if (referenceDate.HasValue && command.UpdatedEntryDate > referenceDate.Value)
        {
            errors.Add("Дата въезда в РФ не может быть позже даты первоначальной подачи заявления.");
        }

        if (string.IsNullOrWhiteSpace(command.UpdatedStayAddress))
        {
            errors.Add("Адрес пребывания не может быть пустым.");
        }
        else if (!division.ServesAddress(command.UpdatedStayAddress))
        {
            errors.Add("Выбранное подразделение не обслуживает указанный адрес пребывания.");
        }

        if (string.IsNullOrWhiteSpace(command.UpdatedPassportSeries) ||
            string.IsNullOrWhiteSpace(command.UpdatedPassportNumber))
        {
            errors.Add("Серия и номер паспорта обязательны.");
        }

        if (command.NewDocuments is not null)
        {
            foreach (var doc in command.NewDocuments)
            {
                if (string.IsNullOrWhiteSpace(doc.FileName) || doc.Content.Length == 0)
                {
                    errors.Add("Загружаемый при доработке документ не должен быть пустым.");
                    break;
                }
            }
        }

        if (currentApplication is not null && !currentApplication.HasRevisionChanges(command))
        {
            errors.Add("Внесите изменения в анкету или приложите новые документы перед повторной отправкой.");
        }

        return new ValidationResult(errors.Count == 0, errors);
    }
}
