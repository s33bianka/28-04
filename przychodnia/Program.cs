using przychodnia.Services;

var b = WebApplication.CreateBuilder(args);

b.Services.AddControllers();
b.Services.AddScoped<AppointmentService>();
b.Services.AddEndpointsApiExplorer();
b.Services.AddSwaggerGen();

var app = b.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.MapControllers();
app.Run();
