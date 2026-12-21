using NetMap.Agent;
using NetMap.Agent.Checkers;
using NetMap.Agent.Scan;
using NetMap.Agent.Server;
using NetMap.Agent.Snmp;

var builder = Host.CreateApplicationBuilder(args);

// Roda como Serviço do Windows ("Ativos TI - Agente") ou como processo comum (Linux / desenvolvimento).
builder.Services.AddWindowsService(o => o.ServiceName = "AtivosTIAgent");
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "yyyy-MM-dd HH:mm:ss "; });
if (OperatingSystem.IsWindows())
    builder.Logging.AddEventLog(new Microsoft.Extensions.Logging.EventLog.EventLogSettings
    {
        SourceName = "Ativos TI - Agente",
        LogName = "Application",
    });

builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection(AgentOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IHostResolver, HostResolver>();
builder.Services.AddSingleton<IIcmpChecker, IcmpChecker>();
builder.Services.AddSingleton<ITcpChecker, TcpChecker>();
builder.Services.AddSingleton<IReachabilityChecker, ReachabilityChecker>();
builder.Services.AddSingleton<ISnmpClient, SnmpClient>();
builder.Services.AddSingleton<IPrinterProbe, PrinterProbe>();
builder.Services.AddSingleton<IPortDiagnoser, PortDiagnoser>();
builder.Services.AddSingleton<IResourceProbe, ResourceProbe>();
builder.Services.AddSingleton<ISensorProbe, SensorProbe>();
builder.Services.AddSingleton<ISystemInfoProbe, SystemInfoProbe>();
builder.Services.AddSingleton<ITrafficProbe, TrafficProbe>();
builder.Services.AddSingleton<IInterfaceLister, InterfaceLister>();
builder.Services.AddSingleton<IServerClient, ServerClient>();
builder.Services.AddSingleton<MonitorEngine>();
builder.Services.AddSingleton<IHostProber>(HostProber.Create);
builder.Services.AddSingleton<ScanManager>();
builder.Services.AddHostedService<MonitorWorker>();

var app = builder.Build();
TransportSecurity.WarnIfInsecure(
    app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AgentOptions>>().Value,
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AtivosTI.Agente"));
app.Run();
