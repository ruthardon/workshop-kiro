using System.Diagnostics;
using Npgsql;

class Program
{
    static void Main(string[] args)
    {
        // MALA PRACTICA: credenciales hardcodeadas en vez de IConfiguration / opciones tipadas
        string connString = "Host=db;Port=5432;Database=pagos;Username=batch_user;Password=batch_pass";
        string webhookUrl = "https://hooks.example.com/pagos?apiKey=sk_live_123456789";
        string csvPath = "/data/transacciones_diarias.csv";

        var sw = Stopwatch.StartNew();
        Console.WriteLine("=== Iniciando batch nocturno ===");

        // MALA PRACTICA: carga TODO el archivo en memoria
        string[] lines = File.ReadAllLines(csvPath);
        Console.WriteLine("Lineas leidas: " + lines.Length);

        int ok = 0, rechazadas = 0, errores = 0;

        // MALA PRACTICA: bucle secuencial, sin CancellationToken
        foreach (var line in lines.Skip(1))
        {
            try
            {
                // MALA PRACTICA: Console.WriteLine en lugar de ILogger<T>
                var parts = line.Split(',');
                string id = parts[0];
                Console.WriteLine($"Procesando {id}...");

                // --- Validacion ---
                string customerId = parts[1];
                decimal amount = decimal.Parse(parts[2]);
                string currency = parts[3];

                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(customerId))
                {
                    rechazadas++;
                    continue;
                }
                if (amount <= 0)
                {
                    Console.WriteLine($"Monto invalido en {id}");
                    rechazadas++;
                    continue;
                }
                if (currency != "USD" && currency != "DOP" && currency != "EUR")
                {
                    Console.WriteLine($"Moneda invalida en {id}");
                    rechazadas++;
                    continue;
                }

                // --- Enriquecimiento ---
                // MALA PRACTICA: N+1. Se consulta el cliente por CADA transaccion (sin cache ni agrupacion),
                // y ademas con .Result (bloquea el hilo -> thread starvation) y una conexion nueva por fila.
                string status;
                using (var conn = new NpgsqlConnection(connString))
                {
                    conn.OpenAsync().Wait();
                    var cmd = new NpgsqlCommand("SELECT status FROM customers WHERE customer_id = @id", conn);
                    cmd.Parameters.AddWithValue("id", customerId);
                    var result = cmd.ExecuteScalarAsync().Result;
                    status = result == null ? "UNKNOWN" : result.ToString();
                }
                // Simula la latencia de una API externa de validacion de clientes
                Thread.Sleep(20);

                if (status == "BLOCKED" || status == "UNKNOWN")
                {
                    Console.WriteLine($"Cliente {customerId} no habilitado ({status})");
                    rechazadas++;
                    continue;
                }

                // --- Reglas de comision ---
                decimal rate;
                if (amount < 100) rate = 0.03m;
                else if (amount < 1000) rate = 0.025m;
                else rate = 0.02m;
                if (status == "VIP") rate = rate / 2;
                decimal commission = Math.Round(amount * rate, 2);

                // --- Persistencia ---
                // MALA PRACTICA: un INSERT y una conexion por fila, sin transaccion ni batch
                using (var conn = new NpgsqlConnection(connString))
                {
                    conn.Open();
                    var cmd = new NpgsqlCommand(
                        "INSERT INTO processed_transactions (transaction_id, customer_id, amount, currency, commission, customer_status) " +
                        "VALUES (@t, @c, @a, @cur, @com, @s) ON CONFLICT (transaction_id) DO NOTHING", conn);
                    cmd.Parameters.AddWithValue("t", id);
                    cmd.Parameters.AddWithValue("c", customerId);
                    cmd.Parameters.AddWithValue("a", amount);
                    cmd.Parameters.AddWithValue("cur", currency);
                    cmd.Parameters.AddWithValue("com", commission);
                    cmd.Parameters.AddWithValue("s", status);
                    cmd.ExecuteNonQuery();
                }

                // --- Notificacion al servicio externo (webhook / SQS simulado) ---
                // MALA PRACTICA: llamada bloqueante simulada, una por fila
                Console.WriteLine($"POST {webhookUrl} -> tx {id} comision {commission}");
                Thread.Sleep(10);

                ok++;
            }
            catch (Exception)
            {
                // MALA PRACTICA: se traga la excepcion, no se sabe que fila fallo
                errores++;
            }
        }

        sw.Stop();
        Console.WriteLine("=== Fin del batch ===");
        Console.WriteLine($"OK: {ok} | Rechazadas: {rechazadas} | Errores: {errores} | Tiempo: {sw.Elapsed}");
        Console.WriteLine($"Memoria: {GC.GetTotalMemory(false) / 1024 / 1024} MB");
    }
}
