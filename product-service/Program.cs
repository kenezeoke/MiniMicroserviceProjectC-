using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.json", optional:false, reloadOnChange:true);

builder.Services.AddDbContext<ProductDbContext>(opt => opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Ensure DB + seed
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
    db.Database.Migrate();
    if (!db.Products.Any())
    {
        db.Products.AddRange(new Product { Name = "Keyboard", Price = 49.99m },
                             new Product { Name = "Mouse", Price = 25.00m },
                             new Product { Name = "Monitor", Price = 199.99m });
        db.SaveChanges();
    }
}

app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/", () => "Product Service");

// Public endpoints
app.MapGet("/products", async (ProductDbContext db) => await db.Products.ToListAsync());
app.MapGet("/products/{id:int}", async (int id, ProductDbContext db) =>
    await db.Products.FindAsync(id) is Product p ? Results.Ok(p) : Results.NotFound()
);

app.MapPost("/products", async (Product input, ProductDbContext db) =>
{
    db.Products.Add(input);
    await db.SaveChangesAsync();
    return Results.Created($"/products/{input.Id}", input);
});

app.Run();

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
}
public class ProductDbContext : DbContext
{
    public ProductDbContext(DbContextOptions<ProductDbContext> opts) : base(opts) { }
    public DbSet<Product> Products => Set<Product>();
}
