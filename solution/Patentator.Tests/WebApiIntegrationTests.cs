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

        // 1. Unauthenticated requests return 401 Unauthorized (never 403).
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/officer/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/applicant/applications")).StatusCode);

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

        // 3. Initiate & complete NDFL payment (server computes 6500 * 1).
        var payResp = await applicantClient.PostAsJsonAsync("/api/applicant/payments", new { paid_months_count = 1 });
        Assert.Equal(HttpStatusCode.Created, payResp.StatusCode);
        var payJson = await payResp.Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = payJson.GetProperty("payment_id").GetInt32();
        var txId = payJson.GetProperty("external_tx_id").GetString()!;

        var bankComplete = await applicantClient.PostAsJsonAsync(
            $"/api/bank/sessions/{txId}/completion",
            new { approved = true });
        Assert.Equal(HttpStatusCode.OK, bankComplete.StatusCode);

        var confResp = await applicantClient.PostAsync($"/api/applicant/payments/{paymentId}/confirmation", null);
        Assert.Equal(HttpStatusCode.OK, confResp.StatusCode);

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

        // 5. Strict boolean checks on pickup and typo endpoints -> 400 Bad Request for string "false" or missing fields.
        using var officerClient = factory.CreateClient();
        var loginResp = await officerClient.PostAsJsonAsync("/api/sessions", new { phone = "+79001110001", sms_code = "123456" });
        Assert.Equal(HttpStatusCode.Created, loginResp.StatusCode);
        var officerToken = (await loginResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("session_token").GetString()!;
        officerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", officerToken);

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
}
