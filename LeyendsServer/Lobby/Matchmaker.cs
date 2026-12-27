namespace LeyendsServer;

public static class Matchmaker
{
    /// <summary>
    /// Elige grupos enteros que sumen exactamente <paramref name="size"/> jugadores.
    /// Tiene prioridad quien lleva más tiempo en la cola (el principio de la lista).
    /// </summary>
    /// <returns>Los grupos elegidos, o null si todavía no hay combinación posible.</returns>
    public static List<Group>? Pick(IReadOnlyList<Group> queue, int size)
    {
        // reach[i, n]: con los grupos desde i hasta el final se puede sumar exactamente n.
        var reach = new bool[queue.Count + 1, size + 1];
        reach[queue.Count, 0] = true;
        for (int i = queue.Count - 1; i >= 0; i--)
        {
            int members = queue[i].Members.Count;
            for (int n = 0; n <= size; n++)
                reach[i, n] = reach[i + 1, n] || (n >= members && reach[i + 1, n - members]);
        }
        if (!reach[0, size]) return null;

        var picked = new List<Group>();
        int left = size;
        for (int i = 0; left > 0; i++)
        {
            int members = queue[i].Members.Count;
            if (left < members || !reach[i + 1, left - members]) continue;
            picked.Add(queue[i]);
            left -= members;
        }
        return picked;
    }
}
