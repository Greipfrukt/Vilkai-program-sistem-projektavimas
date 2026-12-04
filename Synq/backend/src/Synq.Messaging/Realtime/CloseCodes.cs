namespace Synq.Messaging.Realtime;

/// <summary>WebSocket uždarymo kodai (yaml /ws „Close codes“). Klientas pagal juos nusprendžia, ar ir kaip jungtis iš naujo.</summary>
public static class CloseCodes
{
    /// <summary>Normalus uždarymas – klientas nesijungia iš naujo.</summary>
    public const int Normal = 1000;

    /// <summary>Instancija stabdoma (graceful shutdown) – klientas jungiasi iš karto (į kitą instanciją).</summary>
    public const int GoingAway = 1001;

    /// <summary>Sesija nebegalioja – klientas eina į prisijungimo puslapį.</summary>
    public const int SessionInvalid = 4001;

    /// <summary>Atimta prieiga prie pasirinkto workspace – klientas renkasi kitą.</summary>
    public const int AccessRevoked = 4003;

    /// <summary>Nebuvo heartbeat 30 s.</summary>
    public const int HeartbeatTimeout = 4008;

    /// <summary>Daugiau nei 20 kadrų per sekundę – jungtis iš naujo po 10 s.</summary>
    public const int RateLimited = 4029;
}
