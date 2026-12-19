"use client";

export default function DeletePartnerButton({kind,id,name}:{kind:string;id:string;name:string}) {
  return <form method="post" action="/admin/api/partners/delete" onSubmit={event=>{
    if(!window.confirm(`آیا از حذف «${name}» مطمئن هستید؟ همکار دارای سوابق یا شناسه بانکی بیرونی حذف نمی‌شود.`)) event.preventDefault();
  }}>
    <input type="hidden" name="kind" value={kind}/><input type="hidden" name="id" value={id}/>
    <button type="submit" className="admin-partner-delete">حذف</button>
  </form>;
}
