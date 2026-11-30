using BankSphere.Gateway;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankSphereGateway();

var app = builder.Build();
app.UseBankSphereGateway();
app.Run();

public partial class Program;
