namespace FullstackTemplate.UnitTests.SourceGenerators;

using Shouldly;

public partial class QueryInputAnalyzerTests
{
    [Test]
    [Arguments("if (!request.Ids.All(id => EntityId.IsValid(id, Tenant.IdPrefix))) return false;")]
    [Arguments("if (!request.Ids.All(PostgresText.CanStore)) return false;")]
    [Arguments("foreach (var id in request.Ids) { if (!EntityId.IsValid(id, Tenant.IdPrefix)) return false; }")]
    [Arguments("foreach (var id in request.Ids ?? []) { if (!EntityId.IsValid(id, Tenant.IdPrefix)) return false; }")]
    [Arguments("foreach (var raw in request.Ids) { var id = raw.Trim(); if (!EntityId.IsValid(id, Tenant.IdPrefix)) return false; }")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++) { if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }")]
    [Arguments("if (request.Ids?.All(id => EntityId.IsValid(id, Tenant.IdPrefix)) == false) return false;")]
    [Arguments("if (request.Ids?.All(PostgresText.CanStore) == false) return false;")]
    [Arguments("if (request.Ids.Any(id => !PostgresText.CanStore(id))) return false;")]
    [Arguments("if (request.Ids.Where(id => !PostgresText.CanStore(id)).Any()) return false;")]
    [Arguments("if (request.Ids.Any(id => PostgresText.CanStore(id) == false)) return false;")]
    [Arguments("if (request.Ids.Any(id => false == PostgresText.CanStore(id))) return false;")]
    [Arguments("if (request.Ids.Any(id => PostgresText.CanStore(id) is false)) return false;")]
    [Arguments("if (request.Ids.Any(id => PostgresText.CanStore(id) != true)) return false;")]
    [Arguments("if (request.Ids.Any(id => true != PostgresText.CanStore(id))) return false;")]
    [Arguments("if (request.Ids.Any(id => PostgresText.CanStore(id) is not true)) return false;")]
    public async Task a_request_list_that_a_check_of_each_item_checks_first_has_no_diagnostics(string check)
    {
        // Act
        var diagnostics = await RunInHandler($"""
            {check}
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    [Arguments("if (!EntityId.IsValid(request.Ids[0], Tenant.IdPrefix)) return false;")]
    [Arguments("var first = request.Ids[0]; if (!EntityId.IsValid(first, Tenant.IdPrefix)) return false;")]
    [Arguments("if (!request.Ids.Any(PostgresText.CanStore)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id))) return false;")]
    [Arguments("if (!request.Ids.Where(PostgresText.CanStore).Any()) return false;")]
    [Arguments("if (!request.Ids.Any(id => id.Length > 0 && PostgresText.CanStore(id))) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) || id.Length == 0)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) == true)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) is true)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) != false)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) is not false)) return false;")]
    [Arguments("if (!request.Ids.Any(id => PostgresText.CanStore(id) || false)) return false;")]
    public async Task a_check_of_one_item_of_a_request_list_gets_fstqry001(string check)
    {
        // Act
        var diagnostics = await RunInHandler($"""
            {check}
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Ids");
    }

    [Test]
    [Arguments("""var t = id; t = "x";""")]
    [Arguments("""var t = id; t += "x";""")]
    [Arguments("""var t = id; (t, _) = ("x", 1);""")]
    [Arguments("var t = id; Change(ref t);")]
    [Arguments("var t = id; Fill(out t);")]
    public async Task a_check_of_a_copy_of_each_item_that_the_code_assigns_again_gets_fstqry001(string copy)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            foreach (var id in request.Ids) { {{copy}} if (!PostgresText.CanStore(t)) return false; }
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Ids");
    }

    [Test]
    [Arguments("for (var i = 1; i < request.Ids.Length; i++)")]
    [Arguments("for (var i = 0; i < request.Ids.Length - 1; i++)")]
    [Arguments("for (var i = 0; i <= request.Ids.Length - 2; i++)")]
    [Arguments("for (var i = 0; i < 1; i++)")]
    [Arguments("for (var i = 0; i < other.Length; i++)")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i += 2)")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i = i + 2)")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++, i++)")]
    [Arguments("for (var i = 0; ; i++)")]
    [Arguments("for (var i = request.Ids.Length - 2; i >= 0; i--)")]
    [Arguments("for (var i = request.Ids.Length - 1; i > 0; i--)")]
    [Arguments("for (var i = other.Length - 1; i >= 0; i--)")]
    [Arguments("for (var i = request.Ids.Length - 1; i >= 0; i -= 2)")]
    [Arguments("for (var i = 0; i <= request.Ids.Length; i++)")]
    [Arguments("for (var i = 0; i > request.Ids.Length; i++)")]
    [Arguments("for (var i = 0; 0 < request.Ids.Length; i++)")]
    [Arguments("for (var i = request.Ids.Length - 1; 0 >= 0; i--)")]
    [Arguments("for (var i = request.Ids.Length - 1; i >= 1; i--)")]
    [Arguments("for (var i = request.Ids.Length + 1; i >= 0; i--)")]
    [Arguments("for (int i = 0, j = 0; i < request.Ids.Length; j++)")]
    [Arguments("for (int i = 0, j = 0; i < request.Ids.Length; j += 1)")]
    [Arguments("for (int i = request.Ids.Length - 1, j = 0; i >= 0; j--)")]
    [Arguments("for (int i = request.Ids.Length - 1, j = 0; i >= 0; j -= 1)")]
    public async Task a_for_loop_that_skips_an_item_gets_fstqry001(string loop)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            string[] other = ["a"];
            {{loop}} { if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Ids");
    }

    [Test]
    [Arguments("for (var i = 0; i < request.Names.Capacity; i++)")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++)")]
    public async Task a_for_loop_that_does_not_read_the_size_of_the_same_list_gets_fstqry001(string loop)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            {{loop}} { if (!EntityId.IsValid(request.Names[i], Tenant.IdPrefix)) return false; }
            return await dbContext.Users.AnyAsync(u => request.Names.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Names");
    }

    [Test]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++) { i++; if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }")]
    [Arguments("for (var i = 0; i < request.Ids.Length; ) { if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; i += 2; }")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++) { ref var alias = ref i; alias += 1; if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++) { Move(ref i); if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i++) { Put(out i); if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }")]
    public async Task a_for_loop_that_moves_its_index_in_the_body_gets_fstqry001(string loop)
    {
        // Act
        var diagnostics = await RunInHandler($"""
            {loop}
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Ids");
    }

    [Test]
    [Arguments("for (var i = 0; i < request.Ids.Length; ++i)")]
    [Arguments("for (var i = 0; i < request.Ids.Length; i += 1)")]
    [Arguments("for (int i = 0; i < request.Ids.Length; i++)")]
    [Arguments("for (var i = request.Ids.Length - 1; i >= 0; i--)")]
    [Arguments("for (var i = request.Ids.Length - 1; i >= 0; --i)")]
    [Arguments("for (var i = request.Ids.Length - 1; i >= 0; i -= 1)")]
    public async Task a_for_loop_that_reaches_each_item_has_no_diagnostics(string loop)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            {{loop}} { if (!EntityId.IsValid(request.Ids[i], Tenant.IdPrefix)) return false; }
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    public async Task a_for_loop_over_the_count_of_a_list_has_no_diagnostics()
    {
        // Act
        var diagnostics = await RunInHandler("""
            for (var i = 0; i < request.Names.Count; i++)
            {
                var name = request.Names[i].Trim();
                if (!PostgresText.CanStore(name))
                    return false;
            }

            return await dbContext.Users.AnyAsync(u => request.Names.Contains(u.Id), cancellationToken);
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    private const string EachName = "for (var i = 0; i < request.Names.Count; i++) { if (!PostgresText.CanStore(request.Names[i])) return false; }";

    [Test]
    [Arguments(EachName, "request.Names[0]")]
    [Arguments(EachName, "request.Names[0].Trim()")]
    [Arguments(EachName, "request.Names[request.Names.Count - 1]")]
    [Arguments(EachName, """request.Names[0] + "a" """)]
    [Arguments("for (var i = 0; i < request.RoList.Count; i++) { if (!PostgresText.CanStore(request.RoList[i])) return false; }", "request.RoList[0]")]
    [Arguments("for (var i = request.Names.Count - 1; i >= 0; i--) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i += 1) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i++) { if (!PostgresText.CanStore(request.Names[i].Trim())) return false; }", "request.Names[0]")]
    [Arguments("""for (var i = 0; i < request.Names.Count; i++) { if (!PostgresText.CanStore(request.Names[i] ?? "")) return false; }""", "request.Names[0]")]
    [Arguments("""for (var i = 0; i < request.Names.Count; i++) { if (!PostgresText.CanStore(request.Names?[i] ?? "")) return false; }""", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i++) { var name = request.Names[i]; if (!PostgresText.CanStore(name)) return false; }", "request.Names[0]")]
    [Arguments("foreach (var name in request.Names) { if (!PostgresText.CanStore(name)) return false; }", "request.Names[0]")]
    [Arguments("foreach (var name in request.Names) { if (!PostgresText.CanStore(name)) return false; }", "request.Names[0].Trim()")]
    [Arguments("if (!request.Names.All(name => PostgresText.CanStore(name))) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.All(PostgresText.CanStore)) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.TrueForAll(PostgresText.CanStore)) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.Select(PostgresText.CanStore).All(ok => ok)) return false;", "request.Names[0]")]
    [Arguments("request.Names.ForEach(name => { if (!PostgresText.CanStore(name)) throw new ArgumentException(name); });", "request.Names[0]")]
    [Arguments("if (request.Names.Any(name => !PostgresText.CanStore(name))) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Any(name => PostgresText.CanStore(name) is false)) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Exists(name => !PostgresText.CanStore(name))) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Count(name => !PostgresText.CanStore(name)) > 0) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.FirstOrDefault(name => !PostgresText.CanStore(name)) is not null) return false;", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.Items.Count; i++) { if (!PostgresText.CanStore(request.Items[i].Name)) return false; }", "request.Items[0].Name")]
    [Arguments("for (var i = 0; i < request.Table.Count; i++) { for (var j = 0; j < request.Table[i].Count; j++) { if (!PostgresText.CanStore(request.Table[i][j])) return false; } }", "request.Table[0][1]")]
    [Arguments("for (var j = 0; j < request.Table[0].Count; j++) { if (!PostgresText.CanStore(request.Table[0][j])) return false; }", "request.Table[0][1]")]
    [Arguments("foreach (var cell in request.Table[0]) { if (!PostgresText.CanStore(cell)) return false; }", "request.Table[0][1]")]
    [Arguments("if (!PostgresText.CanStore(request.Items[0].Name)) return false;", "request.Items[0].Name")]
    [Arguments("if (!PostgresText.CanStore(request.Table[0][1])) return false;", "request.Table[0][1]")]
    public async Task a_check_of_each_item_counts_for_a_compare_of_one_item(string check, string text)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            {{check}}
            return await dbContext.Users.AnyAsync(u => u.Identifier == {{text}}, cancellationToken);
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    public async Task a_check_of_each_item_counts_for_a_second_loop_with_another_index()
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            {{EachName}}
            for (var index = 0; index < request.Names.Count; index++)
            {
                if (await dbContext.Users.AnyAsync(u => u.Identifier == request.Names[index], cancellationToken))
                    return true;
            }

            return false;
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    [Arguments("for (var i = 1; i < request.Names.Count; i++) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.Names.Count - 1; i++) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[request.Names.Count - 1]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i += 2) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[1]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i++, i++) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[1]")]
    [Arguments("for (var i = 0; i < request.Names.Count; i++) { i++; if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[0]")]
    [Arguments("for (var i = 0; i < request.RoList.Count; i++) { if (!PostgresText.CanStore(request.Names[i])) return false; }", "request.Names[0]")]
    [Arguments(EachName, "request.RoList[0]")]
    [Arguments("foreach (var name in request.RoList) { if (!PostgresText.CanStore(name)) return false; }", "request.Names[0]")]
    [Arguments("foreach (var name in request.Names.Skip(1)) { if (!PostgresText.CanStore(name)) return false; }", "request.Names[0]")]
    [Arguments("if (!request.Names.Skip(1).All(PostgresText.CanStore)) return false;", "request.Names[0]")]
    [Arguments("if (!PostgresText.CanStore(request.Names[0])) return false;", "request.Names[request.Names.Count - 1]")]
    [Arguments("for (var i = 1; i < request.Items.Count; i++) { if (!PostgresText.CanStore(request.Items[i].Name)) return false; }", "request.Items[0].Name")]
    [Arguments("for (var i = 0; i < request.Items.Count; i++) { if (!PostgresText.CanStore(request.Items[i].Name)) return false; }", "request.Dto.Name")]
    [Arguments("if (!PostgresText.CanStore(request.Items[0].Name)) return false;", "request.Items[1].Name")]
    [Arguments("for (var j = 0; j < request.Table[0].Count; j++) { if (!PostgresText.CanStore(request.Table[0][j])) return false; }", "request.Table[1][0]")]
    [Arguments("foreach (var cell in request.Table[0]) { if (!PostgresText.CanStore(cell)) return false; }", "request.Table[1][0]")]
    [Arguments("if (!PostgresText.CanStore(request.Table[0][0])) return false;", "request.Table[0][1]")]
    [Arguments("foreach (var text in request.Bag) { if (!PostgresText.CanStore(text)) return false; }", "request.Bag.Label")]
    [Arguments("if (!request.Names.Any(PostgresText.CanStore)) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.Any(name => PostgresText.CanStore(name))) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.Exists(PostgresText.CanStore)) return false;", "request.Names[0]")]
    [Arguments("var valid = request.Names.Where(PostgresText.CanStore).ToList(); if (valid.Count == 0) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Where(name => PostgresText.CanStore(name)).ToList().Count == 0) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.FindAll(PostgresText.CanStore).Count == 0) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Find(PostgresText.CanStore) is null) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.FirstOrDefault(PostgresText.CanStore) is null) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.First(name => PostgresText.CanStore(name)) is null) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.Count(PostgresText.CanStore) == 0) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.SkipWhile(PostgresText.CanStore).Any()) return false;", "request.Names[0]")]
    [Arguments("if (request.Names.TakeWhile(PostgresText.CanStore).Count() == 0) return false;", "request.Names[0]")]
    [Arguments("if (!request.Names.Zip(request.RoList, (a, b) => PostgresText.CanStore(b)).Any()) return false;", "request.Names[0]")]
    [Arguments("request.Names.ForEach(name => PostgresText.CanStore(name));", "request.Names[0]")]
    public async Task a_check_that_does_not_reach_the_item_gets_fstqry001(string check, string text)
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            {{check}}
            return await dbContext.Users.AnyAsync(u => u.Identifier == {{text}}, cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe(text);
    }

    [Test]
    public async Task a_check_of_each_item_after_the_query_gets_fstqry001()
    {
        // Act
        var diagnostics = await RunInHandler($$"""
            var found = await dbContext.Users.AnyAsync(u => u.Identifier == request.Names[0], cancellationToken);
            {{EachName}}
            return found;
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Names[0]");
    }

    [Test]
    public async Task a_check_of_a_copy_of_a_copy_of_each_item_has_no_diagnostics()
    {
        // Act
        var diagnostics = await RunInHandler("""
            foreach (var id in request.Ids)
            {
                var copy = id;
                var last = copy;
                if (!PostgresText.CanStore(last))
                    return false;
            }

            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        diagnostics.ShouldBeEmpty();
    }

    [Test]
    public async Task a_check_of_each_item_of_another_list_gets_fstqry001()
    {
        // Act
        var diagnostics = await RunInHandler("""
            string[] other = ["a"];
            if (!other.All(id => EntityId.IsValid(id, Tenant.IdPrefix)))
                return false;
            return await dbContext.Users.AnyAsync(u => request.Ids.Contains(u.Id), cancellationToken);
            """);

        // Assert
        Text(diagnostics.ShouldHaveSingleItem()).ShouldBe("request.Ids");
    }
}
