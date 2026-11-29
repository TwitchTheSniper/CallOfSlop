namespace CallOfSlop;

/// <summary>Crew members' names: "First Last" by the member's name number, from the names lists in Crew/People.json (<see cref="CrewPeople"/>).</summary>
public static class CrewNames
{
    /// <summary>A member's name by its number.</summary>
    public static string Of(ushort number) => CrewPeople.NameOf(number);
}
