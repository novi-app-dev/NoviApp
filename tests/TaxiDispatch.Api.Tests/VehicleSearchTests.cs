using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace TaxiDispatch.Api.Tests;

/// <summary>Vehicle search (admin pickers): every typed word matches the plate, car number, make or model.</summary>
[Collection(ApiCollection.Name)]
public class VehicleSearchTests(ApiFactory api)
{
    private HttpClient Staff => api.Client(api.AdminToken);

    private async Task<List<int>> Search(string text)
    {
        var page = await Staff.GetJsonAsync<JsonElement>($"/api/vehicles?pageSize=500&search={Uri.EscapeDataString(text)}");
        return page.GetProperty("items").EnumerateArray().Select(v => v.GetProperty("id").GetInt32()).ToList();
    }

    [Fact]
    public async Task Make_and_model_words_match_together()
    {
        var model = $"Zq{Data.Next()}";
        var plate = $"LJ Q{Data.Next()}";
        var number = $"Q{Data.Next()}";
        var car = await Staff.PostJsonAsync<IdDto>("/api/vehicles", new
        {
            registration = plate, vehicleNumber = number, make = "VW", model, seats = 4,
        });

        Assert.Contains(car.Id, await Search($"VW {model}"));
        Assert.Contains(car.Id, await Search($"{model.ToLowerInvariant()} vw"));
        Assert.Contains(car.Id, await Search(plate));              // plate with a space = one plate
        Assert.Contains(car.Id, await Search(number));
        Assert.Contains(car.Id, await Search($"{number} {model}"));
        Assert.DoesNotContain(car.Id, await Search($"Škoda {model}"));
        Assert.DoesNotContain(car.Id, await Search("VW %"));      // % is matched literally
    }

    [Fact]
    public async Task A_duplicate_names_the_field_in_the_users_language()
    {
        var number = $"Q{Data.Next()}";
        await Staff.PostJsonAsync<IdDto>("/api/vehicles", new { registration = $"LJ Q{Data.Next()}", vehicleNumber = number, make = "VW", model = "ID4", seats = 4 });
        var again = new { registration = $"LJ Q{Data.Next()}", vehicleNumber = number, make = "VW", model = "ID4", seats = 4 };

        var res = await Staff.PostAsJsonAsync("/api/vehicles", again);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("This car number is already used by another record",
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());

        var sl = new HttpRequestMessage(HttpMethod.Post, "/api/vehicles") { Content = JsonContent.Create(again) };
        sl.Headers.AcceptLanguage.ParseAdd("sl");
        var slRes = await Staff.SendAsync(sl);
        Assert.Equal("To vrednost (polje številka vozila) že uporablja drug zapis",
            (await slRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }
}
