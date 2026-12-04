using System.Security.Cryptography;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Dlog;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Infrastructure.Persistence;

public static class SeedData
{
    /// <param name="enableDemoData">When false, only catalog/protocol seeds run — no sample transit customer or lab terminals.</param>
    public static async Task EnsureSeedAsync(HostPlatformDbContext db, bool enableDemoData = true, CancellationToken ct = default,
        SeedExecutionEvidence? evidence = null)
    {
        evidence?.Require("DlogMessageTypes", "CraftCommandTypes", "CloseDemoSession",
            "MaintenanceExampleCatalogue", "CardCatalogueAndBalances");
        Task Observe(string id, Func<Task> action) => evidence == null ? action() : evidence.RunAsync(db, id, action, ct);
        await Observe("DlogMessageTypes", () => EnsureDlogMessageTypesAsync(db, ct, evidence));
        await Observe("CraftCommandTypes", () => EnsureCraftCommandTypesSeedAsync(db, ct, evidence));
        await Observe("CloseDemoSession", () => CloseDemoSessionAsync(db, ct, evidence));

        await Observe("MaintenanceExampleCatalogue", async () =>
        {
            if (SeedExecutionEvidence.Decide(evidence, "demo-enabled", enableDemoData))
            {
                var added = await MaintenanceExampleCatalogue.StageMissingAsync(db, ct);
                if (SeedExecutionEvidence.Decide(evidence, "missing-descriptions", added > 0)) await db.SaveChangesAsync(ct);
            }
        });

        if (!enableDemoData)
        {
            evidence?.Require("RatingRepair");
            await Observe("RatingRepair", () => EnsureRatingSeedAsync(db, ct, evidence));
            await Observe("CardCatalogueAndBalances", () => EnsureCardSeedAsync(db, ct, evidence));
            return;
        }

        var hadCustomers = await db.Customers.AnyAsync(ct);
        if (hadCustomers)
        {
            evidence?.Require("RatingRepair", "LabInstallSetAndAssignment");
            await Observe("RatingRepair", () => EnsureRatingSeedAsync(db, ct, evidence));
            await Observe("CardCatalogueAndBalances", () => EnsureCardSeedAsync(db, ct, evidence));
            await Observe("LabInstallSetAndAssignment", () => EnsureLabInstallSetAsync(db, ct, evidence));
            return;
        }

        evidence?.Require("FleetAndHistory", "LabInstallSetAndAssignment");
        await Observe("FleetAndHistory", () => CreateFleetAndHistoryAsync(db, ct));
        await Observe("CardCatalogueAndBalances", () => EnsureCardSeedAsync(db, ct, evidence));
        await Observe("LabInstallSetAndAssignment", () => EnsureLabInstallSetAsync(db, ct, evidence));
    }

    private static async Task CreateFleetAndHistoryAsync(HostPlatformDbContext db, CancellationToken ct)
    {
        var cust = new Customer { Name = "Sample Transit Co", Code = "STC" };
        db.Customers.Add(cust);
        await db.SaveChangesAsync(ct);

        var site = new Site { CustomerId = cust.Id, Name = "Downtown Shelter", Code = "DTS" };
        var fw = new FirmwareVersion { Label = "reference-sample", BuildId = "seed" };
        var te = new TransportEndpoint { Kind = TransportKind.Tcp, DisplayName = "lab-gateway", ConnectionString = "tcp://127.0.0.1:7000" };
        var grp = new TerminalGroup { CustomerId = cust.Id, Name = "Fleet A" };
        db.AddRange(site, fw, te, grp);
        await db.SaveChangesAsync(ct);

        var term = new Terminal
        {
            SiteId = site.Id,
            TerminalGroupId = grp.Id,
            TransportEndpointId = te.Id,
            FirmwareVersionId = fw.Id,
            TerminalIdHex = "0102030405",
            DisplayName = "Payphone-01",
            Status = TerminalOperationalStatus.Provisioned
        };
        db.Terminals.Add(term);
        await db.SaveChangesAsync(ct);

        db.TerminalEvents.Add(new TerminalEvent
        {
            TerminalId = term.Id,
            EventType = "provisioned",
            OccurredAtUtc = DateTime.UtcNow,
            PayloadJson = """{"source":"seed"}"""
        });

        var tdRate = new TableDefinition
        {
            Name = "Rate table (firmware payload)",
            TableNumber = 10,
            Description =
                "Firmware rate-table image for distribution. The host stores, hashes, and versions the raw table bytes; " +
                "it does not parse manufacturer-specific EEPROM layout. Validate shape against lab captures or OEM docs before field use."
        };
        var tdLcd = new TableDefinition
        {
            Name = "LCD / NPA–NXX dialing tables",
            TableNumber = 20,
            Description =
                "Least-cost and numbering-plan (NPA/NXX) dialing tables for the payphone LCD path. " +
                "The host ships the payload as delivered; record layout and wire compression (e.g. DLOG paged table families) are defined in terminal firmware."
        };
        var tdIw = new TableDefinition
        {
            Name = "Instant-win configuration",
            TableNumber = 30,
            Description =
                "Promotional instant-win parameters and thresholds as an opaque firmware table. " +
                "The host provides secure storage, audit, and download scheduling; it does not interpret game rules or odds."
        };
        var ts = new TableSet
        {
            Name = "Default Host Tables",
            CustomerId = cust.Id,
            IsDefault = true,
            Status = TableSetStatus.Draft
        };
        db.AddRange(tdRate, tdLcd, tdIw, ts);
        await db.SaveChangesAsync(ct);

        foreach (var (def, sortOrder) in new[] { (tdRate, 0), (tdLcd, 1), (tdIw, 2) })
        {
            var raw = new byte[] { 0x01, (byte)(def.TableNumber % 256), 0x02 };
            var sha = TablePayloadHasher.Sha256Hex(raw);
            var tp = new TablePayload
            {
                RawContent = raw,
                Sha256Hex = sha,
                LengthBytes = raw.Length
            };
            db.TablePayloads.Add(tp);
            await db.SaveChangesAsync(ct);
            db.TableVersions.Add(new TableVersion
            {
                TableSetId = ts.Id,
                TableDefinitionId = def.Id,
                TableRevision = 1,
                TablePayloadId = tp.Id,
                PayloadSha256Hex = sha,
                SortOrder = sortOrder,
                ValidationPassed = true,
                Checksum = SHA256.HashData(raw)
            });
        }

        await db.SaveChangesAsync(ct);
        ts.Status = TableSetStatus.Published;
        ts.PublishedAtUtc = DateTime.UtcNow;
        ts.PublishGeneration = 1;
        await db.SaveChangesAsync(ct);

        var nccSession = new NccSession
        {
            TerminalId = term.Id,
            Status = NccSessionStatus.Closed,
            StartedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            EndedAtUtc = DateTime.UtcNow.AddMinutes(-4),
            CorrelationId = "ncc-seed",
            LastFrameSample = new byte[] { 0x02, 0x00, 0x05, 0x01, 0x02, 0x03, 0x04, 0x05, 0x03 }
        };
        db.NccSessions.Add(nccSession);
        await db.SaveChangesAsync(ct);

        var seedRaw = new byte[] { 0x3F, 0x00 }; // 63 = DLOG_MT_RATE_REQUEST (wire type in first octet)
        db.DlogTransactions.Add(new DlogTransaction
        {
            TerminalId = term.Id,
            NccSessionId = nccSession.Id,
            Direction = (int)DlogDirection.TerminalToHost,
            MessageType = 63,
            MessageTypeName = "DLOG_MT_RATE_REQUEST",
            RawPayload = seedRaw,
            DecodedJson = "{}",
            IsUnknownMessageType = false,
            ImmediateClear = true,
            ProcessingStatus = (int)DlogProcessingStatus.Decoded,
            IdempotencyKey = DlogIdempotency.ComputeKey(
                seedRaw,
                DlogDirection.TerminalToHost,
                term.Id,
                nccSession.Id,
                "seed-session",
                null),
            CapturedAtUtc = DateTime.UtcNow,
            SessionCorrelationId = "seed-session"
        });

        var rp = new RatePlan { Name = "Local default", CustomerId = cust.Id, Mode = RatingMode.RealTimeRated };
        db.RatePlans.Add(rp);
        await db.SaveChangesAsync(ct);
        var ver = new RatePlanVersion
        {
            RatePlanId = rp.Id,
            VersionNumber = 1,
            Status = RatePlanVersionStatus.Published,
            PublishedAtUtc = DateTime.UtcNow
        };
        db.RatePlanVersions.Add(ver);
        await db.SaveChangesAsync(ct);
        db.RateRules.AddRange(
            new RateRule
            {
                RatePlanVersionId = ver.Id,
                Priority = 900,
                MatchKind = RateRuleMatchKind.Prefix,
                Pattern = "900",
                Outcome = RateRuleOutcome.Block,
                RatePerMinuteUsd = 0,
                Expression = """{"note":"Seed catalog — block premium 900"}"""
            },
            new RateRule
            {
                RatePlanVersionId = ver.Id,
                Priority = 850,
                MatchKind = RateRuleMatchKind.Prefix,
                Pattern = "911",
                Outcome = RateRuleOutcome.Emergency,
                RatePerMinuteUsd = 0,
                Expression = "{}"
            },
            new RateRule
            {
                RatePlanVersionId = ver.Id,
                Priority = 700,
                MatchKind = RateRuleMatchKind.Prefix,
                Pattern = "555",
                Outcome = RateRuleOutcome.Rated,
                RatePerMinuteUsd = 0.02m,
                Expression = """{"label":"local-test-prefix"}"""
            },
            new RateRule
            {
                RatePlanVersionId = ver.Id,
                Priority = 600,
                MatchKind = RateRuleMatchKind.Prefix,
                Pattern = "1",
                Outcome = RateRuleOutcome.Rated,
                RatePerMinuteUsd = 0.05m,
                Expression = """{"label":"long-distance-prefix-1"}"""
            });
        await db.SaveChangesAsync(ct);
        var catalogLow = new Tariff
        {
            RatePlanVersionId = ver.Id,
            Name = "Seed catalog destination",
            RatePerMinuteUsd = 0.03m,
            Notes = "Prefix 333 — no overlapping prefix rule"
        };
        var catalogPeak = new Tariff
        {
            RatePlanVersionId = ver.Id,
            Name = "Seed catalog peak",
            RatePerMinuteUsd = 0.15m,
            Notes = "UTC 10:00–13:00 window"
        };
        db.Tariffs.AddRange(catalogLow, catalogPeak);
        await db.SaveChangesAsync(ct);
        db.DestinationPrefixes.Add(new DestinationPrefix
        {
            RatePlanVersionId = ver.Id,
            PrefixDigits = "333",
            TariffId = catalogLow.Id,
            Notes = "Tariff catalog integration seed"
        });
        db.TimeBands.Add(new TimeBand
        {
            RatePlanVersionId = ver.Id,
            DayOfWeekMask = 127,
            StartMinuteOfDay = 600,
            EndMinuteOfDay = 780,
            TariffId = catalogPeak.Id
        });
        await db.SaveChangesAsync(ct);
        rp.PublishedVersionId = ver.Id;
        db.DialedNumberClasses.AddRange(
            new DialedNumberClass
            {
                CustomerId = null,
                ClassName = "Emergency services (seed)",
                Pattern = "911",
                MatchKind = RateRuleMatchKind.Prefix,
                IsEmergency = true,
                SortOrder = 1
            },
            new DialedNumberClass
            {
                CustomerId = null,
                ClassName = "Community information (seed)",
                Pattern = "611",
                MatchKind = RateRuleMatchKind.Prefix,
                IsFree = true,
                SortOrder = 3
            },
            new DialedNumberClass
            {
                CustomerId = null,
                ClassName = "Toll-free (seed)",
                Pattern = "1800",
                MatchKind = RateRuleMatchKind.Prefix,
                IsFree = true,
                SortOrder = 5
            },
            new DialedNumberClass
            {
                CustomerId = null,
                ClassName = "Pay-per-call block (seed)",
                Pattern = "1900",
                MatchKind = RateRuleMatchKind.Prefix,
                IsBlocked = true,
                SortOrder = 10
            },
            new DialedNumberClass
            {
                CustomerId = null,
                ClassName = "Directory assistance (seed)",
                Pattern = "411",
                MatchKind = RateRuleMatchKind.Prefix,
                IsFree = true,
                SortOrder = 15
            });
        db.AuditEvents.Add(new AuditEvent
        {
            Category = "seed",
            Action = "database",
            Actor = "system",
            Resource = "HostPlatformDbContext",
            DetailJson = """{"message":"initial seed"}""",
            CorrelationId = "seed"
        });

        var pkg = new FirmwarePackage
        {
            Name = "Lab bundle",
            VersionLabel = "0.0.0-seed",
            ArtifactChecksum = Convert.FromHexString(
                "0909090909090909090909090909090909090909090909090909090909090909"),
            ArtifactSizeBytes = 1024,
            MetadataJson = """{"simulation":true}"""
        };
        db.FirmwarePackages.Add(pkg);
        await db.SaveChangesAsync(ct);

        db.FirmwareUpdateJobs.Add(new FirmwareUpdateJob
        {
            TerminalId = term.Id,
            FirmwarePackageId = pkg.Id,
            Status = FirmwareUpdateJobStatus.Simulation,
            SimulationMode = true,
            SafetyStateJson = """{"note":"simulation only"}"""
        });

        await db.SaveChangesAsync(ct);

    }

    /// <summary>
    /// Lab install set for the demo terminal: short version bytes for types 21, 26, 31, 33, and 73.
    /// Does not replace an assignment an operator already saved.
    /// </summary>
    private static async Task EnsureLabInstallSetAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        var term = await db.Terminals.FirstOrDefaultAsync(t => t.TerminalIdHex == "0102030405", ct);
        evidence?.Decision("terminal-absent", term == null);
        if (term == null)
            return;

        const string setName = "Lab install set";
        var set = await db.TableSets.FirstOrDefaultAsync(s => s.Name == setName, ct);
        evidence?.Decision("set-absent", set == null);
        if (set == null)
        {
            var customerId = await db.Sites.AsNoTracking()
                .Where(s => s.Id == term.SiteId)
                .Select(s => (Guid?)s.CustomerId)
                .FirstOrDefaultAsync(ct);
            set = new TableSet
            {
                Name = setName,
                CustomerId = customerId,
                IsDefault = false,
                Status = TableSetStatus.Draft
            };
            db.TableSets.Add(set);
            await db.SaveChangesAsync(ct);

            var specs = new (int Number, string Name, int Order)[]
            {
                (21, "Terminal parameters", 0),
                (26, "Feature configuration", 1),
                (31, "Install parameters", 2),
                (33, "Modem parameters", 3),
                (73, "Rate table", 4)
            };
            foreach (var spec in specs)
            {
                var def = await db.TableDefinitions.FirstOrDefaultAsync(d => d.TableNumber == spec.Number, ct);
                evidence?.Decision("definition-absent", def == null);
                if (def == null)
                {
                    def = new TableDefinition
                    {
                        Name = spec.Name,
                        TableNumber = spec.Number,
                        Description = "Lab install payload. Short version bytes for the management call. Not a firmware image."
                    };
                    db.TableDefinitions.Add(def);
                    await db.SaveChangesAsync(ct);
                }

                var raw = new byte[] { (byte)spec.Number, 0x01 };
                var sha = TablePayloadHasher.Sha256Hex(raw);
                var payload = new TablePayload
                {
                    RawContent = raw,
                    Sha256Hex = sha,
                    LengthBytes = raw.Length
                };
                db.TablePayloads.Add(payload);
                await db.SaveChangesAsync(ct);
                db.TableVersions.Add(new TableVersion
                {
                    TableSetId = set.Id,
                    TableDefinitionId = def.Id,
                    TableRevision = 1,
                    TablePayloadId = payload.Id,
                    PayloadSha256Hex = sha,
                    SortOrder = spec.Order,
                    ValidationPassed = true,
                    Checksum = SHA256.HashData(raw)
                });
            }

            await db.SaveChangesAsync(ct);
            set.Status = TableSetStatus.Published;
            set.PublishedAtUtc = DateTime.UtcNow;
            set.PublishGeneration = 1;
            await db.SaveChangesAsync(ct);
        }

        if (SeedExecutionEvidence.Decide(evidence, "assignment-exists", await db.TerminalTableAssignments.AnyAsync(a => a.TerminalId == term.Id, ct)))
            return;

        await new TableDistributionService(db).AssignTableSetAsync(term.Id, set.Id, set.CustomerId, term.SiteId, ct);
    }

    /// <summary>Idempotent card rails catalog + lab account — safe alongside partial upgrades.</summary>
    private static async Task EnsureCardSeedAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        var specs = new (string Name, string Code, CardType Dt, bool AllowNeg, bool TestFx)[]
        {
            ("Magstripe (seed)", "MAG", CardType.Magstripe, false, true),
            ("Generic smartcard (seed)", "SC", CardType.Smartcard, false, false),
            ("EPurse host ledger (seed)", "EP", CardType.EPurse, false, false),
            ("Mondex rail (seed)", "MDX", CardType.Mondex, false, false),
            ("Smart City rail (seed)", "SMC", CardType.SmartCity, false, false),
            ("Proton rail (seed)", "PTN", CardType.Proton, false, false),
        };

        foreach (var s in specs)
        {
            if (SeedExecutionEvidence.Decide(evidence, "product-exists", await db.CardProducts.AnyAsync(p => p.Code == s.Code, ct)))
                continue;
            db.CardProducts.Add(new CardProduct
            {
                Name = s.Name,
                Code = s.Code,
                DefaultCardType = s.Dt,
                AllowNegativeBalance = s.AllowNeg,
                IsTestFixtureCatalogEntry = s.TestFx
            });
        }

        await db.SaveChangesAsync(ct);

        var scTypes = new (string Code, string Name, int Atr, CardType Map, string Notes)[]
        {
            ("SC_GPM416", "Smart City GPM416 (sample)", 1, CardType.SmartCity, "See docs/protocols/host_platform/smart_city"),
            ("PTN_SAMPLE", "Proton sample", 2, CardType.Proton, "See docs/protocols/host_platform/proton"),
            ("EP_PURSE", "EPurse spare-table slice", 0, CardType.EPurse, "See docs/protocols/host_platform/epurse"),
        };

        foreach (var t in scTypes)
        {
            if (SeedExecutionEvidence.Decide(evidence, "smartcard-type-exists", await db.SmartcardTypes.AnyAsync(x => x.Code == t.Code, ct)))
                continue;
            db.SmartcardTypes.Add(new SmartcardType
            {
                Code = t.Code,
                Name = t.Name,
                AtrProfile = t.Atr,
                MapsToCardType = t.Map,
                Notes = t.Notes
            });
        }

        await db.SaveChangesAsync(ct);

        var orphanBalances = await db.CardAccounts
            .Where(a => !db.CardBalances.Any(cb => cb.CardAccountId == a.Id))
            .ToListAsync(ct);
        foreach (var a in orphanBalances)
        {
            db.CardBalances.Add(new CardBalance
            {
                CardAccountId = a.Id,
                Amount = a.Balance,
                Currency = "USD"
            });
        }

        if (SeedExecutionEvidence.Decide(evidence, "orphan-balances", orphanBalances.Count > 0))
            await db.SaveChangesAsync(ct);

        if (SeedExecutionEvidence.Decide(evidence, "account-exists", await db.CardAccounts.AnyAsync(ct)))
            return;

        var mag = await db.CardProducts.FirstOrDefaultAsync(p => p.Code == "MAG", ct);
        var term = await db.Terminals.FirstOrDefaultAsync(ct);
        evidence?.Decision("issuance-prerequisite-absent", mag == null || term == null);
        if (mag == null || term == null)
            return;

        var acct = new CardAccount
        {
            CardProductId = mag.Id,
            TerminalId = term.Id,
            PanLast4 = "1111",
            Balance = 50m,
            ResolvedCardType = CardType.Magstripe,
            CredentialTokenRef = "TEST-FIXTURE-TOKEN-MAG-001",
            CredentialKind = CardCredentialKind.TestFixture
        };
        db.CardAccounts.Add(acct);
        await db.SaveChangesAsync(ct);
        db.CardBalances.Add(new CardBalance { CardAccountId = acct.Id, Amount = acct.Balance, Currency = "USD" });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Idempotent: upgrades legacy DBs that have a rate plan row but no published rules (post-migration).
    /// </summary>
    private static async Task EnsureRatingSeedAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        var plan = await db.RatePlans.Include(p => p.Versions).FirstOrDefaultAsync(p => p.Name == "Local default", ct);
        evidence?.Decision("plan-absent", plan == null);
        if (plan == null)
            return;

        var ver = plan.Versions.OrderBy(v => v.VersionNumber).FirstOrDefault();
        evidence?.Decision("version-absent", ver == null);
        if (ver == null)
        {
            ver = new RatePlanVersion
            {
                RatePlanId = plan.Id,
                VersionNumber = 1,
                Status = RatePlanVersionStatus.Draft
            };
            db.RatePlanVersions.Add(ver);
            await db.SaveChangesAsync(ct);
        }

        if (SeedExecutionEvidence.Decide(evidence, "rules-absent", !await db.RateRules.AnyAsync(r => r.RatePlanVersionId == ver.Id, ct)))
        {
            db.RateRules.AddRange(
                new RateRule
                {
                    RatePlanVersionId = ver.Id,
                    Priority = 900,
                    MatchKind = RateRuleMatchKind.Prefix,
                    Pattern = "900",
                    Outcome = RateRuleOutcome.Block,
                    RatePerMinuteUsd = 0,
                    Expression = """{"note":"Seed catalog — block premium 900"}"""
                },
                new RateRule
                {
                    RatePlanVersionId = ver.Id,
                    Priority = 850,
                    MatchKind = RateRuleMatchKind.Prefix,
                    Pattern = "911",
                    Outcome = RateRuleOutcome.Emergency,
                    RatePerMinuteUsd = 0,
                    Expression = "{}"
                },
                new RateRule
                {
                    RatePlanVersionId = ver.Id,
                    Priority = 700,
                    MatchKind = RateRuleMatchKind.Prefix,
                    Pattern = "555",
                    Outcome = RateRuleOutcome.Rated,
                    RatePerMinuteUsd = 0.02m,
                    Expression = """{"label":"local-test-prefix"}"""
                },
                new RateRule
                {
                    RatePlanVersionId = ver.Id,
                    Priority = 600,
                    MatchKind = RateRuleMatchKind.Prefix,
                    Pattern = "1",
                    Outcome = RateRuleOutcome.Rated,
                    RatePerMinuteUsd = 0.05m,
                    Expression = """{"label":"long-distance-prefix-1"}"""
                });
        }

        if (SeedExecutionEvidence.Decide(evidence, "publication-required", plan.PublishedVersionId == null && ver.Status != RatePlanVersionStatus.Published))
        {
            ver.Status = RatePlanVersionStatus.Published;
            ver.PublishedAtUtc = DateTime.UtcNow;
            plan.PublishedVersionId = ver.Id;
        }

        if (SeedExecutionEvidence.Decide(evidence, "destination-absent", !await db.DestinationPrefixes.AnyAsync(d => d.PrefixDigits == "333", ct)))
        {
            var catalogLow = new Tariff
            {
                RatePlanVersionId = ver.Id,
                Name = "Seed catalog destination",
                RatePerMinuteUsd = 0.03m,
                Notes = "Prefix 333 — no overlapping prefix rule"
            };
            var catalogPeak = new Tariff
            {
                RatePlanVersionId = ver.Id,
                Name = "Seed catalog peak",
                RatePerMinuteUsd = 0.15m,
                Notes = "UTC 10:00–13:00 window"
            };
            db.Tariffs.AddRange(catalogLow, catalogPeak);
            await db.SaveChangesAsync(ct);
            db.DestinationPrefixes.Add(new DestinationPrefix
            {
                RatePlanVersionId = ver.Id,
                PrefixDigits = "333",
                TariffId = catalogLow.Id,
                Notes = "Tariff catalog integration seed"
            });
            db.TimeBands.Add(new TimeBand
            {
                RatePlanVersionId = ver.Id,
                DayOfWeekMask = 127,
                StartMinuteOfDay = 600,
                EndMinuteOfDay = 780,
                TariffId = catalogPeak.Id
            });
        }

        if (SeedExecutionEvidence.Decide(evidence, "classes-absent", !await db.DialedNumberClasses.AnyAsync(c => c.Pattern == "911", ct)))
        {
            db.DialedNumberClasses.AddRange(
                new DialedNumberClass
                {
                    CustomerId = null,
                    ClassName = "Emergency services (seed)",
                    Pattern = "911",
                    MatchKind = RateRuleMatchKind.Prefix,
                    IsEmergency = true,
                    SortOrder = 1
                },
                new DialedNumberClass
                {
                    CustomerId = null,
                    ClassName = "Community information (seed)",
                    Pattern = "611",
                    MatchKind = RateRuleMatchKind.Prefix,
                    IsFree = true,
                    SortOrder = 3
                },
                new DialedNumberClass
                {
                    CustomerId = null,
                    ClassName = "Toll-free (seed)",
                    Pattern = "1800",
                    MatchKind = RateRuleMatchKind.Prefix,
                    IsFree = true,
                    SortOrder = 5
                },
                new DialedNumberClass
                {
                    CustomerId = null,
                    ClassName = "Pay-per-call block (seed)",
                    Pattern = "1900",
                    MatchKind = RateRuleMatchKind.Prefix,
                    IsBlocked = true,
                    SortOrder = 10
                },
                new DialedNumberClass
                {
                    CustomerId = null,
                    ClassName = "Directory assistance (seed)",
                    Pattern = "411",
                    MatchKind = RateRuleMatchKind.Prefix,
                    IsFree = true,
                    SortOrder = 15
                });
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Idempotent craft opcode registry — referenced by <see cref="CraftController"/> destructive gates.</summary>
    private static async Task EnsureCraftCommandTypesSeedAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        foreach (var (code, display, destructive, simOnly, notes) in new (string Code, string Display, bool Destructive,
                     bool SimOnly, string Notes)[]
                 {
                     ("ping", "Ping / heartbeat", false, true, "Safe probe — aligns with lab ping command name."),
                     ("craft.table_reload", "Remote table reload", true, true,
                         "HOST_VALIDATION — destructive on terminal; requires audit reason + confirm."),
                     ("craft.erase_nv", "Non-volatile erase / factory reset class", true, true,
                         "Never enqueue without explicit technician acknowledgement."),
                     ("craft.cdr_upload", "CDR / maintenance upload trigger", false, true,
                         "Intent-only until NCC/DLOG channel certified."),
                 })
        {
            if (SeedExecutionEvidence.Decide(evidence, "code-exists", await db.CraftCommandTypes.AnyAsync(t => t.Code == code, ct)))
                continue;
            db.CraftCommandTypes.Add(new CraftCommandType
            {
                Code = code,
                DisplayName = display,
                IsDestructive = destructive,
                DefaultSimulationOnly = simOnly,
                Notes = notes
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task CloseDemoSessionAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        var demo = await db.NccSessions.FirstOrDefaultAsync(
            s => s.CorrelationId == "ncc-seed" && s.Status == NccSessionStatus.Active, ct);
        evidence?.Decision("active-seed-session-absent", demo == null);
        if (demo == null)
            return;
        demo.Status = NccSessionStatus.Closed;
        demo.EndedAtUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureDlogMessageTypesAsync(HostPlatformDbContext db, CancellationToken ct, SeedExecutionEvidence? evidence)
    {
        if (SeedExecutionEvidence.Decide(evidence, "registry-nonempty", await db.DlogMessageTypes.AnyAsync(ct)))
            return;

        foreach (var e in DlogMessageTypeRegistry.AllEntries)
        {
            db.DlogMessageTypes.Add(new DlogMessageType
            {
                MtCode = e.MessageType,
                SymbolName = e.MessageTypeName,
                MessageAction = e.MessageAction,
                ImmediateClear = e.ImmediateClear,
                Notes = e.SourceNote
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
