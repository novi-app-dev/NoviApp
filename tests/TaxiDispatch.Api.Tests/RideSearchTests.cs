namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class RideSearchTests(ApiFactory api)
{
    // open (ordered) rides only: other tests archive finished rides

    [Fact]
    public async Task Text_search_finds_address_note_and_company()
    {
        var admin = api.Client(api.AdminToken);
        var tag = $"Zz{Data.Next()}";
        var company = await Data.CompanyAsync(admin, name: $"Hotel {tag}");
        var byAddress = await Data.RideAsync(admin, pickup: $"{tag} ulica 5, Ljubljana");
        var byNote = await Data.RideAsync(admin, note: $"ring twice {tag.ToLowerInvariant()}");
        var byCompany = await Data.RideAsync(admin, companyId: company.Id);
        await Data.RideAsync(admin); // not this one

        var found = await admin.GetJsonAsync<Paged<RideDto>>($"/api/rides?search={tag}");

        Assert.Equal(3, found.Total);
        Assert.Equal([byAddress.Id, byNote.Id, byCompany.Id], found.Items.Select(r => r.Id).Order());
    }

    [Fact]
    public async Task Ride_number_and_like_characters()
    {
        var admin = api.Client(api.AdminToken);
        var ride = await Data.RideAsync(admin, note: "100% sure_x");

        Assert.Equal(ride.Id, Assert.Single((await admin.GetJsonAsync<Paged<RideDto>>($"/api/rides?search=%23{ride.Id}")).Items).Id);
        // % and _ are literal: "0%_s" must not match "100% sure_x" as a pattern
        Assert.Equal(0, (await admin.GetJsonAsync<Paged<RideDto>>("/api/rides?search=0%25_s")).Total);
    }

    [Fact]
    public async Task Filter_by_payment_type()
    {
        var admin = api.Client(api.AdminToken);
        var tag = $"Pay{Data.Next()}";
        var invoice = await Data.RideAsync(admin, note: tag, paymentTypeId: 3);
        await Data.RideAsync(admin, note: tag, paymentTypeId: 1);

        var found = await admin.GetJsonAsync<Paged<RideDto>>($"/api/rides?search={tag}&paymentTypeId=3");

        Assert.Equal(invoice.Id, Assert.Single(found.Items).Id);
    }
}
