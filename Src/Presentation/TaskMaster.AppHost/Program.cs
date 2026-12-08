using Aspire.Hosting.Dotnet;

var builder = DistributedApplication.CreateBuilder(args);

var redis = builder.AddRedis("redis");

var postgres = builder.AddPostgres("postgres")
                      .WithDataVolume()
                      .WithPgAdmin();

var taskmasterdb = postgres.AddDatabase("taskmasterdb");

// WithDataVolume keeps queued messages across restarts; the management plugin (:15672 via the
// dashboard) is how you inspect queue depth.
var rabbitmq = builder.AddRabbitMQ("rabbitmq")
                      .WithDataVolume()
                      .WithManagementPlugin();

var papercut = builder.AddPapercutSmtp("papercut", 80, 25);

// Projects are added by path (AddDotnetProject) as in the Aspire samples, so the AppHost needs no
// ProjectReferences. Paths are relative to this AppHost project's directory.

// WebApiAuth owns the migrations + seeding, so it goes first and everything
// else that touches the database waits on it.
var webapiauth = builder.AddDotnetProject("webapiauth", "../WebApiAuth/WebApiAuth.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(taskmasterdb)
    .WaitFor(taskmasterdb);

var webapi = builder.AddDotnetProject("webapi", "../WebApi/WebApi.csproj")
    .WithHttpHealthCheck("/health")
    .WithReference(taskmasterdb)
    .WaitFor(taskmasterdb)
    .WaitFor(webapiauth)
    .WithReference(redis)
    .WaitFor(redis)
    .WithReference(papercut)
    .WaitFor(papercut)
    .WithReference(rabbitmq)
    .WaitFor(rabbitmq);

// WebsiteApp doesn't map the ServiceDefaults /health endpoint, so no health check here.
var websiteapp = builder.AddDotnetProject("websiteapp", "../WebsiteApp/WebsiteApp.csproj")
       .WithExternalHttpEndpoints()
       .WithReference(webapiauth)
       .WaitFor(webapiauth)
       .WithReference(webapi)
       .WaitFor(webapi);

// Applied after websiteapp exists, because webapiauth is declared first and the reference points the
// other way. WebApiAuth's IEmailSender factory throws at controller-construction time without it.
webapiauth.WithEnvironment("AppSettings__WebSiteUrl", websiteapp.GetEndpoint("https"));


// The FileJob saga host: outbox relay + the two consumer groups. No WithExplicitStart() any more —
// it used to mean nothing consumed the pipeline unless someone pressed Start in the dashboard.
builder.AddDotnetProject("workerserviceprocess", "../../WorkerServiceProcess/WorkerServiceProcess.csproj")
       .WithReference(taskmasterdb)
       .WaitFor(taskmasterdb)
       .WithReference(rabbitmq)
       .WaitFor(rabbitmq)
       .WaitFor(webapiauth);


builder.AddDotnetProject("webapiemailservice", "../WorkerService/WebApiEmailService/WebApiEmailService.csproj")
       .WithReference(taskmasterdb)
       .WaitFor(taskmasterdb);


builder.Build().Run();
