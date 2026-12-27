using MongoDB.Bson;

namespace LeyendsServer.Tests;

public class MatchmakerTests
{
    private static List<Group> Queue(params int[] sizes) => sizes.Select(size =>
    {
        var group = new Group(new PlayerSession(1, 1, default));
        for (int i = 1; i < size; i++) group.Members.Add(new PlayerSession(1, 1, default));
        return group;
    }).ToList();

    [Theory]
    [InlineData(new[] { 1 }, 2, null)]
    [InlineData(new int[0], 1, null)]
    [InlineData(new[] { 1, 1 }, 2, new[] { 0, 1 })]
    [InlineData(new[] { 1, 1, 1, 1 }, 3, new[] { 0, 1, 2 })]
    [InlineData(new[] { 1, 2 }, 3, new[] { 0, 1 })]
    // El llenado codicioso original se quedaba atascado aquí: metía el 2 y ya no cabía nada más.
    [InlineData(new[] { 2, 2, 3 }, 3, new[] { 2 })]
    [InlineData(new[] { 2, 2, 1 }, 3, new[] { 0, 2 })]
    [InlineData(new[] { 4, 1, 1 }, 2, new[] { 1, 2 })]
    [InlineData(new[] { 2, 2 }, 3, null)]
    public void Elige_grupos_enteros_por_orden_de_llegada(int[] sizes, int room, int[]? expected)
    {
        var queue = Queue(sizes);

        var picked = Matchmaker.Pick(queue, room);

        Assert.Equal(expected?.Select(i => queue[i]), picked);
    }
}
