using LightInDark.Roles;
using LightInDark.Roles.Crewmate;
using Lumen.Game;
using Lumen.Role;
using Lumen.Runtime;
using System;

namespace TestEnv;

internal class Program
{
    static void Main(string[] args)
    {
        EventSystemTests.Run();
        RoleBaseTests.Run();
        AllocationTests.Run();
        LocalizationTests.Run();
        ConfigurationTests.Run();

        var catalog = new RoleCatalog();
        catalog.Register(Sheriff.Definition);

        var players = new[]
        {
            new Player(playerId: 1, isLocal: true),
            new Player(playerId: 2, isLocal: false),
        };

        var assignments = new RoleAssignment[]
        {
            new(1, Sheriff.Definition),
            new(2, Sheriff.Definition), // 测试数据
        };

        GameSession session = GameSession.Create(id: 1, catalog, players);
        session.Start(assignments);

        RoleInstance? role1 = session.GetRole(1);
        RoleInstance? role2 = session.GetRole(2);

        Console.WriteLine(role1 != null && ReferenceEquals(role1, role2)); // false：同职业，不同玩家，不同实例
        Console.WriteLine(ReferenceEquals(players[0].Role, role1));        // true：Player 指向自己的运行实例
        Console.WriteLine(role1?.IsActive);                                // true
        Console.WriteLine(role1?.Player.PlayerId);                         // 1
        Console.WriteLine(role1?.Definition.Key);                          // sheriff

        session.Dispose();

        Console.WriteLine(role1?.IsActive);   // false
        Console.WriteLine(session.GetRole(1)); // null
        Console.WriteLine(players[0].Role);    // null
        Console.WriteLine(session.IsEnded);    // true

        Console.ReadLine();
    }
}
