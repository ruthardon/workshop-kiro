#!/usr/bin/env bash
# Uso: ./scripts/generate-csv.sh [filas]   (por defecto 5000)
ROWS="${1:-5000}"
OUT="$(dirname "$0")/../data/transacciones_diarias.csv"
mkdir -p "$(dirname "$OUT")"
awk -v rows="$ROWS" 'BEGIN {
  srand(42);
  split("USD,DOP,EUR", cur, ",");
  print "transaction_id,customer_id,amount,currency,timestamp,merchant";
  for (i = 1; i <= rows; i++) {
    c = int(rand()*500)+1;
    amt = sprintf("%.2f", rand()*2000 + 1);
    ccy = cur[int(rand()*3)+1];
    if (i % 100 == 0) amt = "-5.00";          # ~1% monto invalido
    if (i % 250 == 0) amt = "abc";            # ~0.4% monto no numerico
    if (i % 400 == 0) ccy = "XXX";            # moneda invalida
    printf "TX%08d,C%04d,%s,%s,2025-01-15T%02d:%02d:%02dZ,Comercio %d\n", i, c, amt, ccy, int(rand()*24), int(rand()*60), int(rand()*60), int(rand()*50)+1;
  }
}' > "$OUT"
echo "Generado $OUT con $ROWS filas"
