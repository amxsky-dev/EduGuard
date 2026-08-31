using EduGuard.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

// 支持以 Windows Service 方式运行
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "EduGuardService";
});

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
