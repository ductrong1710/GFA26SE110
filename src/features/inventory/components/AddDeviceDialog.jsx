import { ImportDialog } from './InventoryImportDialog'

export function AddDeviceDialog({ product, onClose, onSaved }) {
  return <ImportDialog locked products={[product]} productId={product.id} onClose={onClose} onSaved={onSaved} />
}
