using AutoMapper;
using Lamar;
using LMS.Master.BusinessSerive.AI;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Mapper;
using LMS.Master.WebApi.Services.MCP;
using LMS.Master.WebApi.Services;
using ModelContextProtocol.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using IConfiguration = Microsoft.Extensions.Configuration.IConfiguration;
namespace LMS.Master.WebApi
{
    public class Startup
    {
        public IConfiguration Configuration { get; }
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }
        public void ConfigureContainer(ServiceRegistry services)
        {
            services.AddControllers()
                    .AddNewtonsoftJson();

            var jwtIssuer = GetJwtValue("Issuer")?.Trim();
            var jwtAudience = GetJwtValue("Audience")?.Trim();
            var jwtSigningKey = GetJwtValue("SigningKey");
            var jwtLegacySigningKey = GetJwtValue("LegacySigningKey");

            if (string.IsNullOrWhiteSpace(jwtIssuer)
                || string.IsNullOrWhiteSpace(jwtAudience)
                || string.IsNullOrWhiteSpace(jwtSigningKey))
            {
                throw new InvalidOperationException("JWT settings are not configured correctly. Configure Jwt:Issuer, Jwt:Audience and Jwt:SigningKey.");
            }

            var signingKeys = new List<SecurityKey>
            {
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey))
            };

            if (!string.IsNullOrWhiteSpace(jwtLegacySigningKey)
                && !string.Equals(jwtLegacySigningKey, jwtSigningKey, StringComparison.Ordinal))
            {
                signingKeys.Add(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtLegacySigningKey)));
            }

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.RequireHttpsMetadata = true;
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = context =>
                        {
                            var subscriptionStatus = context.Principal?.FindFirst("subscriptionStatus")?.Value;
                            if (!string.Equals(subscriptionStatus, "TrialActive", StringComparison.OrdinalIgnoreCase))
                            {
                                return Task.CompletedTask;
                            }

                            var trialEndRaw = context.Principal?.FindFirst("trialEndUtc")?.Value;
                            if (string.IsNullOrWhiteSpace(trialEndRaw)
                                || !DateTime.TryParse(trialEndRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var trialEndUtc))
                            {
                                context.Fail("Trial end date is missing or invalid.");
                                return Task.CompletedTask;
                            }

                            if (trialEndUtc.ToUniversalTime() <= DateTime.UtcNow)
                            {
                                context.Fail("Trial period has expired.");
                            }

                            return Task.CompletedTask;
                        },
                        OnAuthenticationFailed = context =>
                        {
                            var logger = context.HttpContext.RequestServices
                                .GetRequiredService<ILogger<Startup>>();

                            logger.LogError(
                                context.Exception,
                                "JWT authentication failed: {ErrorType}",
                                context.Exception.GetType().Name);

                            return Task.CompletedTask;
                        }
                    };
                    options.SaveToken = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateIssuerSigningKey = true,
                        ValidateLifetime = true,
                        ValidIssuer = jwtIssuer,
                        ValidAudience = jwtAudience,
                        IssuerSigningKeys = signingKeys,
                        ClockSkew = TimeSpan.Zero
                    };
                });

            services.AddAuthorization();
            services.AddMcpServer()
                .WithHttpTransport()
                .WithTools<LaundryRagMcpTools>()
                .WithTools<LaundryPricingMcpTools>();
            services.Configure<AiIntegrationOptions>(Configuration.GetSection("AI"));
            services.AddHostedService<InspectionNotificationWorker>();
            services.AddDbContext<MasterDbContext>(options =>
                options.UseSqlServer(Configuration.GetConnectionString("MasterDb")));
            services.AddDbContext<AiDbContext>(options =>
                options.UseSqlServer(
                    Configuration.GetConnectionString("MasterDb"),
                    sqlOptions => sqlOptions.MigrationsHistoryTable("__EFMigrationsHistory_Ai", "dbo")));
            LamarConfig.RegisterContainer(services);

            //services.Configure<MailConfiguration>(
            //             Configuration.GetSection(nameof(MailConfiguration)));
            //services.AddSingleton<IMailConfiguration>(sp =>
            //   sp.GetRequiredService<IOptions<MailConfiguration>>().Value);


            var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
            var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
            var xmlPathModel = Path.Combine(AppContext.BaseDirectory, "LMS.Master.WebApi.xml");
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1",
                    new OpenApiInfo
                    {
                        Title = "LMS Master API",
                        Description = "LMS Master API"
                    });

                if (File.Exists(xmlPath))
                {
                    c.IncludeXmlComments(xmlPath);
                }

                if (File.Exists(xmlPathModel) && !string.Equals(xmlPath, xmlPathModel, StringComparison.OrdinalIgnoreCase))
                {
                    c.IncludeXmlComments(xmlPathModel);
                }

                c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Enter your JWT access token."
                });
                c.AddSecurityRequirement(new OpenApiSecurityRequirement
                   {
                       {
                          new OpenApiSecurityScheme
                            {
                              Reference = new OpenApiReference
                               {
                                 Type = ReferenceType.SecurityScheme,
                                 Id = "Bearer"
                               }
                           },
                       Array.Empty<string>()
                       }
                    });
                });
            var mappingConfig = new MapperConfiguration(mc =>
            {
                mc.AddProfile(new MapperProfile());
            });
            IMapper mapper = mappingConfig.CreateMapper();
            services.AddSingleton(mapper);

            services.AddCors(c =>
            {
                var allowed = Configuration["Cors:AllowedOrigins"];
                c.AddPolicy("AllowUI", options =>
                {
                    if (string.IsNullOrWhiteSpace(allowed) || allowed == "*")
                    {
                        options.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
                    }
                    else
                    {
                        options.WithOrigins(allowed.Split(';', System.StringSplitOptions.RemoveEmptyEntries))
                               .AllowAnyHeader()
                               .AllowAnyMethod();
                    }
                });
            });
        }
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            else
            {
                app.UseHsts();
            }
            app.UseHttpsRedirection();
            app.UseRouting();
            app.UseCors("AllowUI");
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                if (env.IsDevelopment())
                {
                    c.SwaggerEndpoint("/swagger/v1/swagger.json", "LMS Master Api v1");
                }
                else
                {
                    c.SwaggerEndpoint(Configuration["VirtualDirectory"] + "/swagger/v1/swagger.json", "LMS Master Api v1");
                }
            });
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapMcp("/mcp").RequireAuthorization();
                endpoints.MapControllers();
            });
        }

        private string GetJwtValue(string name)
        {
            var envValue = Environment.GetEnvironmentVariable($"Jwt__{name}");
            if (!string.IsNullOrWhiteSpace(envValue))
            {
                return envValue;
            }

            return Configuration[$"Jwt:{name}"];
        }
    }
}

