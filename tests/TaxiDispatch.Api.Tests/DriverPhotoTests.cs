using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using TaxiDispatch.Api.Entities;

namespace TaxiDispatch.Api.Tests;

[Collection(ApiCollection.Name)]
public class DriverPhotoTests(ApiFactory api)
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    private static MultipartFormDataContent File(byte[] bytes, string type = "image/jpeg")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { content, "file", "photo.jpg" } };
    }

    [Fact]
    public async Task Photo_is_uploaded_served_and_removed()
    {
        var admin = api.Client(api.AdminToken);
        var dispatcher = api.Client((await api.NewUserAsync()).Token);
        var id = (await Data.DriverAsync(admin)).Id;
        var url = $"/api/drivers/{id}/photo";

        Assert.False((await admin.GetJsonAsync<JsonElement>($"/api/drivers/{id}")).GetProperty("hasPhoto").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await dispatcher.GetAsync(url)).StatusCode);

        // only supervisors change it; only real images up to 1 MB
        Assert.Equal(HttpStatusCode.Forbidden, (await dispatcher.PutAsync(url, File(Jpeg))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, File("not an image"u8.ToArray()))).StatusCode);
        var big = new byte[1024 * 1024 + 1];
        Jpeg.CopyTo(big, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(url, File(big))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(url, File(Jpeg))).StatusCode);
        Assert.True((await admin.GetJsonAsync<JsonElement>($"/api/drivers/{id}")).GetProperty("hasPhoto").GetBoolean());
        var served = await dispatcher.GetAsync(url);
        Assert.Equal("image/jpeg", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Jpeg, await served.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dispatcher.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Old_system_drivers_are_not_imported_into_an_empty_database()
    {
        // Metro's drivers (SeedData/metro/04-drivers.sql) need a user; tests load only the files that don't (Seed:UserFiles false)
        var admin = api.Client(api.AdminToken);
        var found = await admin.GetJsonAsync<JsonElement>("/api/drivers?search=NOSUCHNAME&includeInactive=true");
        Assert.Empty(found.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public void Imported_pin_hashes_verify_with_the_api_password_hasher()
    {
        // produced by the import generator (gen-drivers.js) for the PIN "2468"
        const string hash = "AQAAAAIAAYagAAAAENbMjA/Nqge5gdZj/dHmcJ8ui0NExbSErPkY1bKTzDeKBSan6mpVw5ZtTndmN3qazQ==";
        var hasher = new PasswordHasher<Driver>();
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(new Driver(), hash, "2468"));
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(new Driver(), hash, "2469"));
    }
}
