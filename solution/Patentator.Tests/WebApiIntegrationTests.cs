using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Patentator.Tests;

public class WebApiIntegrationTests
{
    [Fact]
    public async Task Auth_StrictBooleans_And_HttpEndToEndFlow_WorkCorrectly()
    {
        await using var factory = new PatentatorWebFactory();
        using var client = factory.CreateClient();

        // 1. Unauthenticated requests return 401 Unauthorized, unknown /api/* returns 404, wrong verb returns 405.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/officer/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/applicant/applications")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/does-not-exist")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync("/api/rules-summary", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/bank/pay/TX-DEMO")).StatusCode);

        // 2. Register applicant -> 201 Created.
        var smsResp = await client.PostAsJsonAsync("/api/sms-confirmations", new { phone = "+79998887766" });
        Assert.Equal(HttpStatusCode.Created, smsResp.StatusCode);

        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3).ToString("yyyy-MM-dd");
        var regResp = await client.PostAsJsonAsync("/api/users", new
        {
            phone = "+79998887766",
            sms_code = "123456",
            full_name = "Каримов Сардор",
            birth_date = "1993-02-14",
            citizenship = "Узбекистан",
            passport_series = "AA",
            passport_number = "9988776",
            is_hqs = false,
            is_hqs_family = false,
            is_resettlement = false,
            is_resettlement_family = false,
            entry_date = entryDate,
            stay_address = "г. Тюмень, Центральный район, ул. Ленина, д. 10"
        });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regJson = await regResp.Content.ReadFromJsonAsync<JsonElement>();
        var applicantToken = regJson.GetProperty("session_token").GetString()!;

        using var applicantClient = factory.CreateClient();
        applicantClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", applicantToken);

        // Applicant cannot access officer endpoints -> 403 Forbidden.
        Assert.Equal(HttpStatusCode.Forbidden, (await applicantClient.GetAsync("/api/officer/queue")).StatusCode);

        // 3. Initiate & complete NDFL payment (server computes 6500 * 1 and bank decides internally).
        var payResp = await applicantClient.PostAsJsonAsync("/api/applicant/payments", new { paid_months_count = 1 });
        Assert.Equal(HttpStatusCode.Created, payResp.StatusCode);
        var payJson = await payResp.Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = payJson.GetProperty("payment_id").GetInt32();
        var txId = payJson.GetProperty("external_tx_id").GetString()!;

        // Unauthenticated bank session access -> 401 Unauthorized.
        using var anonClient = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync($"/api/bank/sessions/{txId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.PostAsync($"/api/bank/sessions/{txId}/completion", null)).StatusCode);

        // Register a second applicant and verify they cannot view or complete someone else's bank session -> 403 Forbidden.
        var sms2Resp = await anonClient.PostAsJsonAsync("/api/sms-confirmations", new { phone = "+79998887755" });
        Assert.Equal(HttpStatusCode.Created, sms2Resp.StatusCode);
        var reg2Resp = await anonClient.PostAsJsonAsync("/api/users", new
        {
            phone = "+79998887755",
            sms_code = "123456",
            full_name = "Петров Азиз",
            birth_date = "1992-07-20",
            citizenship = "Узбекистан",
            passport_series = "AB",
            passport_number = "1122334",
            is_hqs = false,
            is_hqs_family = false,
            is_resettlement = false,
            is_resettlement_family = false,
            entry_date = entryDate,
            stay_address = "г. Тюмень, Центральный район, ул. Ленина, д. 12"
        });
        Assert.Equal(HttpStatusCode.Created, reg2Resp.StatusCode);
        var token2 = (await reg2Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_token").GetString()!;
        using var applicant2Client = factory.CreateClient();
        applicant2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token2);
        Assert.Equal(HttpStatusCode.Forbidden, (await applicant2Client.GetAsync($"/api/bank/sessions/{txId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await applicant2Client.PostAsync($"/api/bank/sessions/{txId}/completion", null)).StatusCode);

        // Owner completes payment session without client-supplied approved decision.
        var bankComplete = await applicantClient.PostAsync($"/api/bank/sessions/{txId}/completion", null);
        Assert.Equal(HttpStatusCode.OK, bankComplete.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await applicantClient.PostAsync($"/api/bank/sessions/{txId}/completion", null)).StatusCode);

        var confResp = await applicantClient.PostAsync($"/api/applicant/payments/{paymentId}/confirmation", null);
        Assert.Equal(HttpStatusCode.OK, confResp.StatusCode);

        // Server returns payment action flags on /api/applicant/payments.
        var paymentsJson = await (await applicantClient.GetAsync("/api/applicant/payments")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, paymentsJson.GetArrayLength());
        Assert.True(paymentsJson[0].GetProperty("is_usable_for_application").GetBoolean());
        Assert.False(paymentsJson[0].GetProperty("can_pay_in_bank").GetBoolean());
        Assert.False(paymentsJson[0].GetProperty("can_confirm_status").GetBoolean());

        // Server returns filtered divisions by stay_address.
        var matchedDivs = await (await applicantClient.GetAsync("/api/divisions?stay_address=%D0%B3.%20%D0%9C%D0%BE%D1%81%D0%BA%D0%B2%D0%B0")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, matchedDivs.GetArrayLength());

        // Server returns usable_payments and submission eligibility flags (no client-side filtering needed).
        var accessJson = await (await applicantClient.GetAsync("/api/applicant/access-check")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(accessJson.GetProperty("can_submit_application").GetBoolean());
        Assert.Equal(1, accessJson.GetProperty("usable_payments").GetArrayLength());

        var rcptResp = await applicantClient.GetAsync($"/api/payments/{paymentId}/receipt");
        Assert.Equal(HttpStatusCode.OK, rcptResp.StatusCode);
        var rcptText = await rcptResp.Content.ReadAsStringAsync();
        Assert.Contains("6500.00 RUB", rcptText);

        // 4. Submit application via JSON base64 docs -> 201 Created.
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("test-doc-content"));
        var submitResp = await applicantClient.PostAsJsonAsync("/api/applicant/applications", new
        {
            payment_id = paymentId,
            division_id = 1,
            entry_date = entryDate,
            stay_address = "г. Тюмень, Центральный район, ул. Ленина, д. 10",
            passport_series = "AA",
            passport_number = "9988776",
            documents = new[]
            {
                new { doc_type = "PASSPORT_TRANSLATION", file_name = "p.pdf", content_base64 = b64 },
                new { doc_type = "MIGRATION_CARD", file_name = "m.pdf", content_base64 = b64 },
                new { doc_type = "MEDICAL_CERTIFICATE", file_name = "med.pdf", content_base64 = b64 },
                new { doc_type = "LANGUAGE_CERTIFICATE", file_name = "l.pdf", content_base64 = b64 },
                new { doc_type = "NDFL_RECEIPT", file_name = "r.pdf", content_base64 = b64 }
            }
        });
        Assert.Equal(HttpStatusCode.Created, submitResp.StatusCode);
        var appId = (await submitResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("application_id").GetInt32();

        // Missing application returns 404, another applicant's application returns 403.
        Assert.Equal(HttpStatusCode.NotFound, (await applicantClient.GetAsync("/api/applicant/applications/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await applicant2Client.GetAsync($"/api/applicant/applications/{appId}")).StatusCode);

        // After submission, server reports no usable payment and can_submit_application = false.
        var accessAfterJson = await (await applicantClient.GetAsync("/api/applicant/access-check")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(accessAfterJson.GetProperty("can_submit_application").GetBoolean());
        Assert.Equal(0, accessAfterJson.GetProperty("usable_payments").GetArrayLength());

        // 5. Strict boolean checks on pickup and typo endpoints -> 400 Bad Request for string "false" or missing fields.
        using var officerClient = factory.CreateClient();
        var officerSmsResp = await officerClient.PostAsJsonAsync("/api/sms-confirmations", new { phone = "+79001110001" });
        Assert.Equal(HttpStatusCode.Created, officerSmsResp.StatusCode);
        var loginResp = await officerClient.PostAsJsonAsync("/api/sessions", new { phone = "+79001110001", sms_code = "123456" });
        Assert.Equal(HttpStatusCode.Created, loginResp.StatusCode);
        var officerToken = (await loginResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_token").GetString()!;
        officerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", officerToken);

        // Officer cannot access bank payment endpoints -> 403 Forbidden.
        Assert.Equal(HttpStatusCode.Forbidden, (await officerClient.GetAsync($"/api/bank/sessions/{txId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await officerClient.PostAsync($"/api/bank/sessions/{txId}/completion", null)).StatusCode);

        var strBoolContent = new StringContent("""{"is_approved":"false"}""", Encoding.UTF8, "application/json");
        var strBoolResp = await officerClient.PostAsync("/api/typos/1/resolution", strBoolContent);
        Assert.Equal(HttpStatusCode.BadRequest, strBoolResp.StatusCode);

        var missingBoolContent = new StringContent("{}", Encoding.UTF8, "application/json");
        var missingBoolResp = await officerClient.PostAsync("/api/typos/1/resolution", missingBoolContent);
        Assert.Equal(HttpStatusCode.BadRequest, missingBoolResp.StatusCode);

        var missingPickupContent = new StringContent("""{"is_verified_by_applicant":true}""", Encoding.UTF8, "application/json");
        var missingPickupResp = await officerClient.PostAsync("/api/patents/1/pickup", missingPickupContent);
        Assert.Equal(HttpStatusCode.BadRequest, missingPickupResp.StatusCode);

        // Logout -> 204 and token invalidated -> 401.
        var logoutResp = await officerClient.DeleteAsync("/api/sessions/current");
        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await officerClient.GetAsync("/api/officer/queue")).StatusCode);
    }

    [Fact]
    public async Task BankGateway_DeclineMode_IgnoresForgedApprovedPayload()
    {
        await using var factory = new PatentatorWebFactory(new Dictionary<string, string?>
        {
            ["BankGateway:Mode"] = "Decline"
        });
        using var client = factory.CreateClient();

        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2).ToString("yyyy-MM-dd");
        var smsResp = await client.PostAsJsonAsync("/api/sms-confirmations", new { phone = "+79990009988" });
        Assert.Equal(HttpStatusCode.Created, smsResp.StatusCode);
        var regResp = await client.PostAsJsonAsync("/api/users", new
        {
            phone = "+79990009988",
            sms_code = "123456",
            full_name = "Саидов Бобур",
            birth_date = "1991-01-10",
            citizenship = "Таджикистан",
            passport_series = "AA",
            passport_number = "5544332",
            is_hqs = false,
            is_hqs_family = false,
            is_resettlement = false,
            is_resettlement_family = false,
            entry_date = entryDate,
            stay_address = "г. Тюмень, Центральный район, ул. Ленина, д. 5"
        });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var token = (await regResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_token").GetString()!;

        using var applicantClient = factory.CreateClient();
        applicantClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var payResp = await applicantClient.PostAsJsonAsync("/api/applicant/payments", new { paid_months_count = 1 });
        Assert.Equal(HttpStatusCode.Created, payResp.StatusCode);
        var payJson = await payResp.Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = payJson.GetProperty("payment_id").GetInt32();
        var txId = payJson.GetProperty("external_tx_id").GetString()!;

        // Client tries to force approved=true; bank ignores it and returns FAILED.
        var compResp = await applicantClient.PostAsJsonAsync($"/api/bank/sessions/{txId}/completion", new { approved = true });
        Assert.Equal(HttpStatusCode.OK, compResp.StatusCode);
        var compJson = await compResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FAILED", compJson.GetProperty("status").GetString());

        var confResp = await applicantClient.PostAsync($"/api/applicant/payments/{paymentId}/confirmation", null);
        Assert.Equal(HttpStatusCode.Conflict, confResp.StatusCode);
    }
}
