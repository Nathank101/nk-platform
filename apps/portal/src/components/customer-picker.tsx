import type { Customer } from "@/lib/types";

export function CustomerPicker({ customers, selected, action }: { customers: Customer[]; selected?: string; action: string }) {
  return (
    <form action={action} method="get">
      <label className="mono" htmlFor="customer">Customer scope&nbsp;</label>
      <select className="selector" id="customer" name="customer" defaultValue={selected ?? customers[0]?.id}>
        {customers.map((customer) => <option key={customer.id} value={customer.id}>{customer.name}</option>)}
      </select>
      <button className="action secondary" type="submit" style={{ marginLeft: 8 }}>Apply</button>
    </form>
  );
}
