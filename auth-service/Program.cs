using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using BCrypt.Net;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.json", optional:false, reloadOnChange: true);


//EF Core Sqlite
builder.Services.AddDbContext<AuthDbContext> (opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// JWT settings
var jwt = builder.Configuration.GetSection("Jwt");
var signingKey  = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));
builder.Services.AddAuthentication("Bearer")
    .AddJwtBearer("Bearer", opts =>
        {
            opts.TokenValidationParameters  = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = jwt["Issuer"],
                ValidAudience = jwt["Audience"],
                IssuerSigningKey = signingKey
            };
        });
// Add services to the container.
// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    db.Database.Migrate();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();


app.MapGet("/", () => "Auth Service is running");

//register

app.MapPost("/register", async (RegisterDto dto, AuthDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Username) || string.IsNullOrWhiteSpace(dto.Password))
    return Results.BadRequest("username & password required");

    if (await db.Users.AnyAsync(u => u.Username == dto.Username))
    return Results.Conflict("username already exists");

    var user =  new AppUser{ Username = dto.Username, PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password)};
    db.Users.Add(user);
    await db.SaveChangesAsync();
    return Results.Created($"/users/{user.Id}", new {user.Id, user.Username});
});

// Login -> returns JWT
app.MapPost("/login", async (LoginDto dto, AuthDbContext db) =>
{
    var user = await db.Users.FirstOrDefaultAsync(u => u.Username == dto.Username);
    if (user == null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
        return Results.Unauthorized();

    var tokenHandler = new JwtSecurityTokenHandler();
    var claims = new Claim[]
    {
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Username)
    };
    var token = tokenHandler.CreateJwtSecurityToken(
        issuer: jwt["Issuer"],
        audience: jwt["Audience"],
        subject: new ClaimsIdentity(claims),
        expires: DateTime.UtcNow.AddMinutes(double.Parse(jwt["DurationInMinutes"]!)),
        signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)
    );
    var jwtText = tokenHandler.WriteToken(token);
    return Results.Ok(new { token = jwtText });
});


app.Run();

//DTOs & EF classes
public record RegisterDto (string Username, string Password);
public record LoginDto (string Username, string Password);

public class AppUser {
    public int Id {get;set;}
    public string Username {get; set;} = string.Empty;
    public string PasswordHash {get; set;} = string.Empty;
}

public class AuthDbContext : DbContext 
{
    public AuthDbContext(DbContextOptions<AuthDbContext> options) : base(options) {}
    public DbSet<AppUser> Users => Set<AppUser>();

}
