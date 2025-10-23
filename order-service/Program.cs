using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;

// configuration
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.json", optional:false, reloadOnChange:true);

// Db
builder.Services.AddDbContext<OrderDbContext>(opts => opts.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// JWT bearer for protecting endpoints (reuse auth-service settings)
var authCfg = builder.Configuration.GetSection("Auth");
var jwtIssuer = authCfg["Issuer"];
var jwtAudience = authCfg["Audience"];
var authServer = authCfg["Authority"];
var key = Encoding.UTF8.GetBytes(authCfg["Key"]!);

builder.Services.AddAuthentication("Bearer")
    .AddJwtBearer("Bearer", options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidateLifetime = true
        };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddHttpClient("product", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ProductServiceBaseUrl"]!);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
});

builder.Services.AddAuthorization();

var app = builder.Build();

// Ensure DB
using(var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
    db.Database.Migrate();
}

app.UseSwagger();
app.UseSwaggerUI();


app.UseAuthentication();
app.UseAuthorization();


app.MapGet("/", () => "Order Service");

// Public: get orders
app.MapGet("/orders", async (OrderDbContext db) => await db.Orders.ToListAsync());

// Protected endpoint: create order (requires Authorization header with Bearer token issued by auth-service)
app.MapPost("/orders", async (OrderCreateDto dto, OrderDbContext db, IHttpClientFactory httpClientFactory, HttpContext http) =>
{
    // validate product exists by calling product-service
    var client = httpClientFactory.CreateClient("product");
    var productResp = await client.GetAsync($"/products/{dto.ProductId}");
    if (!productResp.IsSuccessStatusCode) return Results.BadRequest("invalid product");

    var productJson = await productResp.Content.ReadAsStringAsync();
    var product = JsonSerializer.Deserialize<ProductDto>(productJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    if (product == null) return Results.BadRequest("invalid product");

    // optionally read user from token
    var userId = http.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    var order = new Order
    {
        ProductId = dto.ProductId,
        Quantity = dto.Quantity,
        Price = product.Price,
        CreatedBy = userId ?? "anonymous",
        CreatedAt = DateTime.UtcNow
    };
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Created($"/orders/{order.Id}", order);
}).RequireAuthorization();

app.Run();

// DTOs & EF models
public record OrderCreateDto(int ProductId, int Quantity);
public class ProductDto { public int Id { get; set; } public string Name { get; set; } = ""; public decimal Price { get; set; } }
public class Order { public int Id { get; set; } public int ProductId { get; set; } public int Quantity { get; set; } public decimal Price { get; set; } public string CreatedBy { get; set; } = ""; public DateTime CreatedAt { get; set; } }
public class OrderDbContext : DbContext
{
    public OrderDbContext(DbContextOptions<OrderDbContext> opts) : base(opts) {}
    public DbSet<Order> Orders => Set<Order>();
}
