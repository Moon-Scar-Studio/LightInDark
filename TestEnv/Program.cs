using System;
using Lumen.Role;
using LightInDark.Roles;
using LightInDark.Roles.Crewmate;

namespace TestEnv;

internal class Program
{
    static void Main(string[] args)
    {
        Console.WriteLine("Hello, World!");
        Console.ReadLine();

        var catalog = new RoleCatalog();
        catalog.Register(Sheriff.Definition);

        var player = new Lumen.Game.Player(playerId: 3, isLocal: true);
        RoleInstance runtime = catalog.CreateInstance(Sheriff.Definition, player);

        runtime.Activate();

        Console.WriteLine(runtime.Definition.MetaData.Key);
        Console.WriteLine(runtime.Definition.MetaData.Category);
        Console.WriteLine(runtime.Definition.MetaData.Team.Key);
        Console.WriteLine(runtime.IsActive);

        runtime.Release();
        Console.WriteLine(runtime.IsActive);
    }
}
